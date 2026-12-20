import { Injectable, inject } from '@angular/core';
import { Observable, of } from 'rxjs';
import { SelectedBabyService } from '../../core/babies/selected-baby.service';
import { GrowthEntry } from '../../core/growth-entries/growth-entry.models';
import { GrowthEntryService } from '../../core/growth-entries/growth-entry.service';
import { localDate } from '../../core/growth-entries/measurement';
import { HistoryPeriod, HistorySource } from '../../core/history/history-source.models';
import { HistoryPage } from '../../core/sections/section.models';
import { formatDate } from '../../core/time/local-date';
import { GrowthEntryComponent } from './growth-entry/growth-entry.component';

/**
 * The Growth section (spec 10) as History lists it (spec 11): an entry is date-only, so it counts as
 * local midnight of its date; its item shows the baby's age on that date. No Birth item.
 */
@Injectable({ providedIn: 'root' })
export class GrowthHistorySource implements HistorySource<GrowthEntry> {
  private readonly api = inject(GrowthEntryService);
  private readonly store = inject(SelectedBabyService);
  readonly item = GrowthEntryComponent;

  page(
    babyId: string,
    cursor: string | null,
    limit: number,
    period: HistoryPeriod,
  ): Observable<HistoryPage<GrowthEntry>> {
    const from = midnightOnOrAfter(period.since);
    const to = period.until ? midnightOnOrAfter(period.until) : undefined;
    if (to !== undefined && from >= to) {
      return of({ entries: [], next: null });
    }
    return this.api.page(babyId, cursor, limit, { from, to });
  }

  time(entry: GrowthEntry): Date {
    return localDate(entry.date);
  }

  kind(entry: GrowthEntry): string {
    return entry.kind;
  }

  inputs(entry: GrowthEntry): Record<string, unknown> {
    return { growthEntry: entry, birthDate: this.store.selected()?.birthDate ?? null };
  }
}

/** Both ends round up because Growth compares the entry's local midnight to the period. */
function midnightOnOrAfter(bound: Date): string {
  const midnight = new Date(bound.getFullYear(), bound.getMonth(), bound.getDate());
  if (midnight < bound) {
    midnight.setDate(midnight.getDate() + 1);
  }
  return formatDate(midnight);
}
