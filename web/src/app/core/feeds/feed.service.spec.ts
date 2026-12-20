import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { firstValueFrom } from 'rxjs';
import { aBottle, aBreastfeed, aSolids } from '../../testing/feeds';
import { translocoTesting } from '../../testing/transloco-testing';
import { AuthService } from '../auth/auth.service';
import { QUEUE_STORAGE_KEY } from '../offline/offline-queue.service';
import {
  BottleDefaults,
  BottleFields,
  BreastfeedState,
  FeedDeleteResult,
  FeedResult,
  SolidsFields,
} from './feed.models';
import { FeedService } from './feed.service';

describe('FeedService', () => {
  let service: FeedService;
  let http: HttpTestingController;

  const fields: BottleFields = {
    startTime: '2026-09-30T10:00:00.000Z',
    milkType: 'formula',
    amountMl: 120,
    notes: null,
  };
  const solids: SolidsFields = {
    startTime: '2026-09-30T12:00:00.000Z',
    mealType: 'lunch',
    food: 'Carrot purée',
    reaction: null,
    notes: null,
  };

  beforeEach(() => {
    localStorage.clear();
    const user = { id: 'u1', email: 'anna@mail.com', displayName: 'Anna', language: 'en' };
    TestBed.configureTestingModule({
      imports: [translocoTesting()],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { state: signal({ user }) } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    });
    service = TestBed.inject(FeedService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  const networkError = { status: 0, statusText: 'Unknown Error' };
  const queuedBodies = () =>
    (JSON.parse(localStorage.getItem(QUEUE_STORAGE_KEY) ?? '[]') as { body: unknown }[]).map(
      (r) => r.body,
    );

  describe('page()', () => {
    it('gets the first page of the baby', async () => {
      const page = firstValueFrom(service.page('b1', null));
      const req = http.expectOne((r) => r.url === '/api/babies/b1/feeds');
      expect(req.request.method).toBe('GET');
      expect(req.request.params.keys()).toEqual([]);
      req.flush({ entries: [aBottle()], next: 'c2' });

      expect(await page).toEqual({ entries: [aBottle()], next: 'c2' });
    });

    it('passes the cursor, page size and range', async () => {
      const from = '2026-03-29T00:00:00.000Z';
      const to = '2026-03-30T00:00:00.000Z';
      const page = firstValueFrom(service.page('b1', 'c2', 10, { from, to }));
      const req = http.expectOne((r) => r.url === '/api/babies/b1/feeds');
      expect(req.request.params.get('cursor')).toBe('c2');
      expect(req.request.params.get('limit')).toBe('10');
      expect(req.request.params.get('from')).toBe(from);
      expect(req.request.params.get('to')).toBe(to);
      req.flush({ entries: [], next: null });

      expect(await page).toEqual({ entries: [], next: null });
    });

    it('leaves the end open for rolling periods', () => {
      const from = '2026-03-29T01:00:00.000Z';
      service.page('b1', null, 50, { from }).subscribe();
      const req = http.expectOne((r) => r.url === '/api/babies/b1/feeds');
      expect(req.request.params.get('from')).toBe(from);
      expect(req.request.params.has('to')).toBe(false);
      req.flush({ entries: [], next: null });
    });

    it('errors when the page fails, so the history offers Try again', async () => {
      const page = firstValueFrom(service.page('b1', null));
      http
        .expectOne((r) => r.url === '/api/babies/b1/feeds')
        .flush(null, { status: 503, statusText: 'Unavailable' });

      await expect(page).rejects.toBeTruthy();
    });
  });

  describe('create()', () => {
    it('posts a bottle with the given client id', async () => {
      const result = firstValueFrom(service.create('b1', 'bottle', fields, 'f1'));
      const req = http.expectOne('/api/feeds');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({ id: 'f1', babyId: 'b1', kind: 'bottle', ...fields });
      req.flush(aBottle(), { status: 201, statusText: 'Created' });

      expect(await result).toEqual<FeedResult>({ ok: true, feed: aBottle() });
    });

    it('posts solids with their kind', async () => {
      const result = firstValueFrom(service.create('b1', 'solids', solids, 'f2'));
      const req = http.expectOne('/api/feeds');
      expect(req.request.body).toEqual({ id: 'f2', babyId: 'b1', kind: 'solids', ...solids });
      req.flush(aSolids(), { status: 201, statusText: 'Created' });

      expect(await result).toEqual<FeedResult>({ ok: true, feed: aSolids() });
    });

    it('posts a breastfeed typed by hand with its durations', async () => {
      const typed = {
        startTime: '2026-09-30T09:00:00.000Z',
        notes: null,
        durations: { leftSeconds: 300, rightSeconds: 180, endedOn: 'left' as const },
      };
      const result = firstValueFrom(service.create('b1', 'breastfeed', typed, 'f3'));
      const req = http.expectOne('/api/feeds');
      expect(req.request.body).toEqual({ id: 'f3', babyId: 'b1', kind: 'breastfeed', ...typed });
      req.flush(aBreastfeed(), { status: 201, statusText: 'Created' });

      expect(await result).toEqual<FeedResult>({ ok: true, feed: aBreastfeed() });
    });

    it('generates a client id when none is given', () => {
      service.create('b1', 'bottle', fields).subscribe();
      const req = http.expectOne('/api/feeds');
      expect(req.request.body.id).toMatch(/^[0-9a-f-]{36}$/);
      req.flush(aBottle());
    });

    it('maps a validation problem to field errors', async () => {
      const result = firstValueFrom(service.create('b1', 'bottle', fields, 'f1'));
      http
        .expectOne('/api/feeds')
        .flush(
          { errors: { amountMl: ['outOfRange'] } },
          { status: 400, statusText: 'Bad Request' },
        );

      expect(await result).toEqual<FeedResult>({ ok: false, errors: { amountMl: 'outOfRange' } });
    });

    it('keeps the feed on the device with its client id when offline', async () => {
      const result = firstValueFrom(service.create('b1', 'bottle', fields, 'f1'));
      http.expectOne('/api/feeds').flush(null, networkError);

      expect(await result).toEqual<FeedResult>({ ok: true, queued: true });
      expect(queuedBodies()).toEqual([{ id: 'f1', babyId: 'b1', kind: 'bottle', ...fields }]);
    });
  });

  describe('update()', () => {
    it('puts the fields', async () => {
      const result = firstValueFrom(service.update('f1', solids));
      const req = http.expectOne('/api/feeds/f1');
      expect(req.request.method).toBe('PUT');
      expect(req.request.body).toEqual(solids);
      req.flush(aSolids());

      expect(await result).toEqual<FeedResult>({ ok: true, feed: aSolids() });
    });

    it('puts a breastfeed with its typed durations', () => {
      const typed = {
        startTime: '2026-09-30T09:00:00.000Z',
        notes: 'calm',
        durations: { leftSeconds: 0, rightSeconds: 600, endedOn: 'right' as const },
      };
      service.update('f3', typed).subscribe();
      const req = http.expectOne('/api/feeds/f3');
      expect(req.request.body).toEqual(typed);
      req.flush(aBreastfeed());
    });

    it('maps a missing feed to its code', async () => {
      const result = firstValueFrom(service.update('f1', fields));
      http
        .expectOne('/api/feeds/f1')
        .flush({ code: 'feedNotFound' }, { status: 404, statusText: 'Not Found' });

      expect(await result).toEqual<FeedResult>({ ok: false, errors: { form: 'feedNotFound' } });
    });

    it('keeps the edit on the device when offline', async () => {
      const result = firstValueFrom(service.update('f1', solids));
      http.expectOne('/api/feeds/f1').flush(null, networkError);

      expect(await result).toEqual<FeedResult>({ ok: true, queued: true });
      expect(queuedBodies()).toEqual([solids]);
    });
  });

  describe('delete()', () => {
    it('deletes the feed', async () => {
      const result = firstValueFrom(service.delete('f1'));
      const req = http.expectOne('/api/feeds/f1');
      expect(req.request.method).toBe('DELETE');
      req.flush(null, { status: 204, statusText: 'No Content' });

      expect(await result).toEqual<FeedDeleteResult>({ ok: true });
    });

    it('maps a failure to a form error', async () => {
      const result = firstValueFrom(service.delete('f1'));
      http.expectOne('/api/feeds/f1').flush(null, { status: 500, statusText: 'Server Error' });

      expect(await result).toEqual<FeedDeleteResult>({ ok: false, errors: { form: 'unknown' } });
    });

    it('keeps the delete on the device when offline', async () => {
      const result = firstValueFrom(service.delete('f1'));
      http.expectOne('/api/feeds/f1').flush(null, networkError);

      expect(await result).toEqual<FeedDeleteResult>({ ok: true, queued: true });
      expect(queuedBodies()).toEqual([null]);
    });
  });

  describe('get()', () => {
    it('gets the feed', async () => {
      const result = firstValueFrom(service.get('f3'));
      http.expectOne({ method: 'GET', url: '/api/feeds/f3' }).flush(aBreastfeed());

      expect(await result).toEqual(aBreastfeed());
    });

    it('gives null for a feed that no longer exists', async () => {
      const result = firstValueFrom(service.get('f3'));
      http
        .expectOne('/api/feeds/f3')
        .flush({ code: 'feedNotFound' }, { status: 404, statusText: 'Not Found' });

      expect(await result).toBeNull();
    });

    it('errors when it cannot be loaded', async () => {
      const result = firstValueFrom(service.get('f3'));
      http.expectOne('/api/feeds/f3').flush(null, networkError);

      await expect(result).rejects.toBeTruthy();
    });
  });

  describe('bottleDefaults()', () => {
    it('gets the baby bottle defaults', async () => {
      const defaults: BottleDefaults = {
        milkType: 'formula',
        lastAmountMl: { breastMilk: 90, formula: 120 },
      };
      const result = firstValueFrom(service.bottleDefaults('b1'));
      http.expectOne('/api/babies/b1/feeds/bottle-defaults').flush(defaults);

      expect(await result).toEqual(defaults);
    });

    it('has no defaults when they cannot be loaded', async () => {
      const result = firstValueFrom(service.bottleDefaults('b1'));
      http
        .expectOne('/api/babies/b1/feeds/bottle-defaults')
        .flush(null, { status: 503, statusText: 'Unavailable' });

      expect(await result).toEqual<BottleDefaults>({
        milkType: null,
        lastAmountMl: { breastMilk: null, formula: null },
      });
    });
  });

  describe('breastfeedState()', () => {
    it('gets the baby breastfeed in progress and last side', async () => {
      const state: BreastfeedState = {
        inProgress: aBreastfeed({ endTime: null }),
        lastSide: 'right',
      };
      const result = firstValueFrom(service.breastfeedState('b1'));
      http.expectOne('/api/babies/b1/feeds/breastfeed').flush(state);
      expect(await result).toEqual(state);
    });

    it('has none when it cannot be loaded', async () => {
      const result = firstValueFrom(service.breastfeedState('b1'));
      http
        .expectOne('/api/babies/b1/feeds/breastfeed')
        .flush(null, { status: 503, statusText: 'Unavailable' });
      expect(await result).toEqual<BreastfeedState>({ inProgress: null, lastSide: null });
    });
  });

  describe('breastfeed timers', () => {
    const at = '2026-09-30T10:00:00.000Z';

    it('starts a side with the client ids and time', async () => {
      const result = firstValueFrom(service.startSide('f3', 'b1', 'left', at, 's1'));
      const req = http.expectOne('/api/feeds/f3/breastfeed/start');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({
        babyId: 'b1',
        segmentId: 's1',
        side: 'left',
        at,
        queued: false,
      });
      req.flush(aBreastfeed(), { status: 201, statusText: 'Created' });
      expect(await result).toEqual<FeedResult>({ ok: true, feed: aBreastfeed() });
    });

    it('generates the segment id when none is given', () => {
      service.startSide('f3', 'b1', 'right', at).subscribe();
      const req = http.expectOne('/api/feeds/f3/breastfeed/start');
      expect(req.request.body.segmentId).toMatch(/^[0-9a-f-]{36}$/);
      req.flush(aBreastfeed());
    });

    it('maps another breastfeed in progress to its code', async () => {
      const result = firstValueFrom(service.startSide('f3', 'b1', 'left', at));
      http
        .expectOne('/api/feeds/f3/breastfeed/start')
        .flush({ code: 'breastfeedInProgress' }, { status: 409, statusText: 'Conflict' });
      expect(await result).toEqual<FeedResult>({
        ok: false,
        errors: { form: 'breastfeedInProgress' },
      });
    });

    it('keeps timer taps on the device when offline, the start marked queued', async () => {
      const result = firstValueFrom(service.startSide('f3', 'b1', 'left', at, 's1'));
      http.expectOne('/api/feeds/f3/breastfeed/start').flush(null, networkError);
      const stop = firstValueFrom(service.stopSide('f3', '2026-09-30T10:02:00.000Z'));

      expect(await result).toEqual<FeedResult>({ ok: true, queued: true });
      expect(await stop).toEqual<FeedResult>({ ok: true, queued: true });
      expect(queuedBodies()).toEqual([
        { babyId: 'b1', segmentId: 's1', side: 'left', at, queued: true },
        { at: '2026-09-30T10:02:00.000Z' },
      ]);
    });

    it('stops the running side', async () => {
      const result = firstValueFrom(service.stopSide('f3', at));
      const req = http.expectOne('/api/feeds/f3/breastfeed/stop');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({ at });
      req.flush(aBreastfeed());
      expect(await result).toEqual<FeedResult>({ ok: true, feed: aBreastfeed() });
    });
  });
});
