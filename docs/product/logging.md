# Logging activities

Home shows the selected baby's cards in the caregiver's chosen order and visibility. Add from a card, choose a kind when prompted, and save in a sheet or wide-screen dialog. Open a recent entry to edit or delete. All activities opens [History](reporting.md) filtered to that section. The app supports English and French, metric units and light and dark themes.

Each card shows the three newest entries, or all entries if there are fewer. Show more includes every entry from the last 24 hours, including the exact cutoff. Growth dates count from local midnight. Show more and Show less use entries already loaded and appear only when there are extra rows. This device remembers the choice for each section.

| Section | What the caregiver records |
| --- | --- |
| Feed | Bottle milk type and ml, solids with food and optional meal and reaction, or a breastfeed. Two independent side-by-side timers accumulate segments. Starting one side stops the other. |
| Sleep | One start and end interval with a single timer. |
| Diaper | Independent wet and dirty toggles, neither for dry, plus rash. Colour and consistency apply only when dirty. |
| Pump | One timed session for the selected baby. Each side can record 0–500 whole ml. Blank means unknown. |
| Health | Medicine name, temperature in °C or both. Dose requires a medicine. Recent names are reusable. No dosing advice or temperature interpretation. |
| Growth | Dated measurements of weight, length and head circumference or milestones. Birth measurements come from the profile. |

## Timers and edits

Start persists immediately. The mini-bar shows running timers and the card action reopens the live entry. Save alone does not start or stop timing. A stopped Sleep or Pump duration edit changes the end time. Restart clears that end and counts from the original start, including the gap. Editing a running duration shifts the start. Breastfeeding accumulates time per side across switches.

One live entry per baby and section is normally allowed. A conflicting online start opens the existing entry. Offline starts can survive as separate entries. Dismissing by tapping outside or Escape drops unsaved form edits but keeps timer actions. Explicitly discarding a new entry can remove the entry created by Start.

## Synchronization

Use client-generated UUIDs for idempotent creates. Track who logged each entry. Timed events use UTC and display locally. Growth and birth dates remain calendar dates. Queue offline mutations on the device, replay in order only under the originating account and reject cross-account replay on the server. History needs a connection. Live polling and return-to-app refresh reconcile other caregivers' edits. Pending changes replay before refreshing lists.
