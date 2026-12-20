import { HttpParams } from '@angular/common/http';

export interface EntryRange {
  from?: string;
  to?: string;
}

export function entryPageParams(
  cursor: string | null,
  limit?: number,
  range?: EntryRange,
): HttpParams {
  let params = new HttpParams();
  if (cursor !== null) params = params.set('cursor', cursor);
  if (limit !== undefined) params = params.set('limit', limit);
  if (range?.from !== undefined) params = params.set('from', range.from);
  if (range?.to !== undefined) params = params.set('to', range.to);
  return params;
}
