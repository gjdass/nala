import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { Baby } from '../../core/babies/baby.models';
import { SelectedBabyService } from '../../core/babies/selected-baby.service';
import { GrowthEntry } from '../../core/growth-entries/growth-entry.models';
import { GrowthEntryService } from '../../core/growth-entries/growth-entry.service';
import { GrowthEntryComponent } from './growth-entry/growth-entry.component';
import { GrowthHistorySource } from './growth-history-source';

describe('GrowthHistorySource', () => {
  const page = { entries: [], next: null };
  const service = { page: vi.fn(() => of(page)) };
  const selected = signal<Baby | null>(null);
  const entry = { id: 'g1', kind: 'milestone', date: '2026-10-09' } as unknown as GrowthEntry;
  let source: GrowthHistorySource;

  beforeEach(() => {
    service.page.mockClear();
    selected.set({ id: 'baby-1', birthDate: '2026-03-02' } as Baby);
    TestBed.configureTestingModule({
      providers: [
        { provide: GrowthEntryService, useValue: service },
        { provide: SelectedBabyService, useValue: { selected } },
      ],
    });
    source = TestBed.inject(GrowthHistorySource);
  });

  it('reads the baby pages from the section list, with the asked limit', () => {
    let loaded: unknown;
    const since = new Date(2026, 2, 29);
    const until = new Date(2026, 2, 30);
    source.page('baby-1', 'c1', 50, { since, until }).subscribe((p) => (loaded = p));

    expect(service.page).toHaveBeenCalledWith('baby-1', 'c1', 50, {
      from: '2026-03-29',
      to: '2026-03-30',
    });
    expect(loaded).toBe(page);
  });

  it('rounds each bound up to the next local midnight when needed', () => {
    const since = new Date(2026, 2, 28, 23, 59);
    const until = new Date(2026, 2, 29, 0, 0, 0, 1);
    source.page('baby-1', null, 50, { since, until }).subscribe();
    expect(service.page).toHaveBeenCalledWith('baby-1', null, 50, {
      from: '2026-03-29',
      to: '2026-03-30',
    });
    source.page('baby-1', null, 50, { since, until: null }).subscribe();
    expect(service.page).toHaveBeenLastCalledWith('baby-1', null, 50, {
      from: '2026-03-29',
      to: undefined,
    });
  });

  it('skips the request when the period contains no local midnight', () => {
    let loaded: unknown;
    source
      .page('baby-1', null, 50, { since: new Date(2026, 2, 29, 1), until: new Date(2026, 2, 30) })
      .subscribe((p) => (loaded = p));
    expect(loaded).toEqual(page);
    expect(service.page).not.toHaveBeenCalled();
  });

  it('times an entry at local midnight of its date, and gives its kind', () => {
    expect(source.time(entry)).toEqual(new Date(2026, 9, 9));
    expect(source.kind(entry)).toBe('milestone');
  });

  it('lists an entry as GrowthEntryComponent, with the selected baby birth date', () => {
    expect(source.item).toBe(GrowthEntryComponent);
    expect(source.inputs(entry)).toEqual({ growthEntry: entry, birthDate: '2026-03-02' });

    selected.set(null);
    expect(source.inputs(entry)).toEqual({ growthEntry: entry, birthDate: null });
  });
});
