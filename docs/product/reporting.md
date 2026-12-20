# History and trends

History combines selected sections for one baby, newest first. The [activity list API](../architecture/application.md#activity-lists) filters each section before paging. The app requests up to 50 entries per section, breaks ties by Home order and displays 20 merged entries at a time. Choose 24 hours, 7 days, 30 days or custom dates (initially 90 days). Filters persist locally. A card shortcut narrows the view to that section. Open an entry for editing.

Rolling periods include their start and have no upper bound. Custom periods run from local midnight on the first day up to, but excluding, local midnight after the last day, including across clock changes. Growth includes dates whose local midnight falls inside the period. If none can qualify, the app skips the Growth request.

Trends is read-only. Choose Feed, Sleep, Diaper, Pump or Growth and navigate periods. Health appears in History only. Section, range and the percentile toggle persist on the device. Timed aggregates use local days in the requested IANA zone, including clock changes. Split durations crossing midnight. Missing days stay out of averages, recorded zeroes count, and the incomplete current day stays out of headline averages and weekly or monthly bars.

- Feed gaps use successive starts across kinds, count on the later day and exclude gaps over eight hours. Breastfeeding totals use each side's segments.
- Sleep night minutes fall between 19:00 and 07:00 local time. A dry diaper still supplies a day of data. Pump volumes distinguish missing measurements from zero.
- Growth charts include birth measurements and dated observations. Milestones appear on the weight chart. Optional WHO bands are on by default for supported ages through day 1826 with a known reference sex and data in range. Age is days since birth. Unspecified sex leaves the measurements visible without bands. The app supplies reference context without interpreting a child's results.

The [web layer](../../web/AGENTS.md#pwa) owns the static WHO reference. [External reads](../architecture/mcp.md) return observations without those bands.
