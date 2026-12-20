import { Type } from '@angular/core';
import { Observable, of, throwError } from 'rxjs';
import { HistoryPage, HistoryPageLoader, SectionKey } from '../sections/section.models';
import { HistoryItem, HistoryPeriod, HistorySource } from './history-source.models';
import { MERGED_PAGE_SIZE, SECTION_PAGE_SIZE, mergedHistoryLoader } from './merged-history-loader';

interface Entry {
  id: string;
  at: string;
}

const NOW = new Date('2026-10-09T12:00:00Z');
const SINCE = new Date(NOW.getTime() - 24 * 3_600_000);
const minutesAgo = (minutes: number) => new Date(NOW.getTime() - minutes * 60_000).toISOString();
const entry = (id: string, minutes: number): Entry => ({ id, at: minutesAgo(minutes) });

/**
 * A fake source serving `entries` (newest first) in pages of the asked limit, recording the calls;
 * `failAt` makes the call with that index fail once.
 */
const fakeSource = (entries: readonly Entry[], failAt?: number) => {
  const calls: { babyId: string; cursor: string | null; limit: number; period: HistoryPeriod }[] =
    [];
  const transferred: Entry[] = [];
  let failed = false;
  const source: HistorySource<Entry> = {
    page(babyId, cursor, limit, period): Observable<HistoryPage<Entry>> {
      calls.push({ babyId, cursor, limit, period });
      if (failAt !== undefined && calls.length - 1 === failAt && !failed) {
        failed = true;
        return throwError(() => new Error('offline'));
      }
      const start = cursor === null ? 0 : Number(cursor);
      const end = start + limit;
      const matching = entries.filter(
        ({ at }) => new Date(at) >= period.since && (!period.until || new Date(at) < period.until),
      );
      const page = matching.slice(start, end);
      transferred.push(...page);
      return of({
        entries: page,
        next: end < matching.length ? String(end) : null,
      });
    },
    time: (e) => new Date(e.at),
    kind: () => 'k',
    item: class {} as Type<unknown>,
    inputs: (e) => ({ e }),
  };
  return { source: source as HistorySource, calls, transferred };
};

/** Runs one call of `loader`, returning the page or the error. */
const call = (loader: HistoryPageLoader<HistoryItem>, cursor: string | null) => {
  let page: HistoryPage<HistoryItem> | undefined;
  let error: unknown;
  loader(cursor).subscribe({ next: (p) => (page = p), error: (e) => (error = e) });
  return { page, error };
};

/** Every page of `loader`, from the first to the last. */
const all = (loader: HistoryPageLoader<HistoryItem>) => {
  const pages: HistoryPage<HistoryItem>[] = [];
  let cursor: string | null = null;
  do {
    const { page } = call(loader, cursor);
    pages.push(page!);
    cursor = page!.next;
  } while (cursor !== null);
  return pages;
};

const ids = (pages: readonly HistoryPage<HistoryItem>[]) =>
  pages.flatMap((p) => p.entries.map((i) => `${i.section}:${i.id}`));

const many = (prefix: string, count: number, everyMinutes: number, offset = 0) =>
  Array.from({ length: count }, (_, i) => entry(`${prefix}${i}`, offset + i * everyMinutes));

describe('mergedHistoryLoader', () => {
  const merge = (sections: [SectionKey, HistorySource][]) =>
    mergedHistoryLoader(
      sections.map(([key, source]) => ({ key, source })),
      'baby-1',
      SINCE,
    );

  it('interleaves the sections newest first, ties by home order then the section own order', () => {
    const feed = fakeSource([entry('f1', 10), entry('f2', 30), entry('f3', 30)]);
    const diaper = fakeSource([entry('d1', 5), entry('d2', 30)]);

    const pages = all(
      merge([
        ['diaper', diaper.source],
        ['feed', feed.source],
      ]),
    );

    expect(ids(pages)).toEqual(['diaper:d1', 'feed:f1', 'diaper:d2', 'feed:f2', 'feed:f3']);
    expect(pages[0].entries[0]).toEqual({
      id: 'd1',
      section: 'diaper',
      entry: entry('d1', 5),
    });
  });

  it('requests only the rolling window, without an upper bound', () => {
    const inWindow = many('f', 49, 1);
    const feed = fakeSource([...inWindow, entry('old', 25 * 60), ...many('older', 60, 1, 26 * 60)]);

    const pages = all(merge([['feed', feed.source]]));

    expect(ids(pages)).toEqual(inWindow.map((e) => `feed:${e.id}`));
    expect(feed.calls).toEqual([
      {
        babyId: 'baby-1',
        cursor: null,
        limit: SECTION_PAGE_SIZE,
        period: { since: SINCE, until: null },
      },
    ]);
  });

  it('reads a section page after page of 50 until its last one', () => {
    const feed = fakeSource(many('f', 120, 1));

    const pages = all(merge([['feed', feed.source]]));

    expect(ids(pages)).toHaveLength(120);
    expect(feed.calls.map((c) => [c.cursor, c.limit])).toEqual([
      [null, 50],
      ['50', 50],
      ['100', 50],
    ]);
  });

  it('hands out pages of 20 in final order, the last with no next', () => {
    const feed = fakeSource(many('f', 30, 2));
    const sleep = fakeSource(many('s', 15, 2, 1));

    const pages = all(
      merge([
        ['feed', feed.source],
        ['sleep', sleep.source],
      ]),
    );

    expect(MERGED_PAGE_SIZE).toBe(20);
    expect(pages.map((p) => p.entries.length)).toEqual([20, 20, 5]);
    expect(pages.at(-1)!.next).toBeNull();
    const times = pages.flatMap((p) => p.entries.map((i) => new Date((i.entry as Entry).at)));
    expect(times).toEqual([...times].sort((a, b) => b.getTime() - a.getTime()));
  });

  it('reads a section next page only when its loaded entries run out, still in order', () => {
    // 60 feeds a minute apart, then one diaper older than all of them: the diaper waits for every feed.
    const feed = fakeSource(many('f', 60, 1));
    const diaper = fakeSource([entry('d', 90)]);

    const pages = all(
      merge([
        ['feed', feed.source],
        ['diaper', diaper.source],
      ]),
    );

    expect(ids(pages)).toEqual([...many('f', 60, 1).map((e) => `feed:${e.id}`), 'diaper:d']);
    expect(feed.calls.map((c) => c.cursor)).toEqual([null, '50']);
    expect(diaper.calls).toHaveLength(1);
  });

  it('fails the load when a section page fails, and Try again goes on with no gap nor duplicate', () => {
    const feed = fakeSource(many('f', 60, 1), 1);
    const sleep = fakeSource(many('s', 10, 7));
    const loader = merge([
      ['feed', feed.source],
      ['sleep', sleep.source],
    ]);

    // The feed's second page fails once: the page asking for it errors, the same call again works.
    const pages: HistoryPage<HistoryItem>[] = [];
    const errors: unknown[] = [];
    let cursor: string | null = null;
    do {
      const { page, error } = call(loader, cursor);
      if (error) {
        expect(page).toBeUndefined();
        errors.push(error);
        continue;
      }
      pages.push(page!);
      cursor = page!.next;
    } while (cursor !== null);

    expect(errors).toHaveLength(1);
    expect(feed.calls.map((c) => c.cursor)).toEqual([null, '50', '50']);
    for (const { period } of feed.calls) {
      expect(period).toEqual({ since: SINCE, until: null });
    }

    const expected = all(
      merge([
        ['feed', fakeSource(many('f', 60, 1)).source],
        ['sleep', fakeSource(many('s', 10, 7)).source],
      ]),
    );
    expect(ids(pages)).toEqual(ids(expected));
  });

  it('starts again from the first page when asked with no cursor', () => {
    const feed = fakeSource(many('f', 30, 1));
    const loader = merge([['feed', feed.source]]);

    const first = call(loader, null).page!;
    call(loader, first.next);
    const again = call(loader, null).page!;

    expect(again).toEqual(first);
  });

  it('excludes the end before paging', () => {
    const UNTIL = new Date(NOW.getTime() - 120 * 60_000);
    const newer = many('new', 70, 1); // 0 to 69 minutes ago: after the end
    const atEnd = entry('end', 120); // exactly at the end: excluded
    const inRange = many('in', 30, 10, 121); // 121 to 411 minutes ago
    const older = many('old', 60, 1, 25 * 60);
    const feed = fakeSource([...newer, atEnd, ...inRange, ...older]);
    const sleep = fakeSource([entry('s-new', 60), entry('s-in', 200)]);

    const pages = all(
      mergedHistoryLoader(
        [
          { key: 'feed', source: feed.source },
          { key: 'sleep', source: sleep.source },
        ],
        'baby-1',
        SINCE,
        UNTIL,
      ),
    );

    // in7 is 191 minutes ago, in8 201: the sleep entry (200) falls between them.
    const feedIds = inRange.map((e) => `feed:${e.id}`);
    expect(ids(pages)).toEqual([...feedIds.slice(0, 8), 'sleep:s-in', ...feedIds.slice(8)]);
    expect(feed.calls).toHaveLength(1);
  });

  it.each([180, 365])('reads only the requested day after %i newer days', (days) => {
    const midnight = (day: number) => new Date(2026, 9, 9 + day);
    const sections = (['feed', 'sleep', 'diaper'] as const).map((key, i) => {
      const count = [8, 5, 7][i];
      const day = (n: number) =>
        Array.from({ length: count }, (_, j) => ({
          id: `${key}-${n}-${j}`,
          at: new Date(midnight(n).getTime() + (count - j - 1) * 3_600_000).toISOString(),
        }));
      const history = Array.from({ length: 410 }, (_, j) => day(days - j)).flat();
      return { key, ...fakeSource(history), expected: day(0) };
    });
    const loader = mergedHistoryLoader(sections, 'baby-1', midnight(0), midnight(1));
    const page = call(loader, null).page!;
    const expected = sections.flatMap((s) => s.expected).sort((a, b) => b.at.localeCompare(a.at));
    expect(page.entries.map((i) => i.entry)).toEqual(expected);
    expect(sections.flatMap((s) => s.calls)).toHaveLength(3);
    expect(sections.flatMap((s) => s.transferred)).toHaveLength(20);
  });

  it('lists nothing, with no next, when no entry falls in the window', () => {
    const feed = fakeSource([entry('old', 25 * 60)]);

    expect(all(merge([['feed', feed.source]]))).toEqual([{ entries: [], next: null }]);
  });
});
