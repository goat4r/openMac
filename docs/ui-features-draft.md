# OpenMAC desktop: quality-of-life features (draft)

Draft, December 18, 2026. Nothing here is built yet. The main window keeps the classic TMAC look; new windows use
the same classic dialog style (`TmacDialogForm`) so they fit in, but they are OpenMAC's own features, not TMAC copies.
The desktop app already runs as administrator, so it can save rules and install the agent without extra prompts.

Size: S = under a day, M = one to two days, L = more. "Backend" says whether the logic already exists.

## Priority 1: scheduling and automation in the app

### 1. Automation window (Tools → Automation…)  · L · backend exists

One window with three tabs, so nobody needs the console for rules and schedules.

```
┌ Automation ──────────────────────────────────────────────────────────────┐
│ [ Rules ] [ Schedules ] [ Agent ]                                        │
│ ┌──────────┬───────────────┬─────────────────────┬──────────────┬──────┐ │
│ │ Name     │ Adapter       │ Network             │ Address      │ On   │ │
│ ├──────────┼───────────────┼─────────────────────┼──────────────┼──────┤ │
│ │ Home     │ All Wi-Fi     │ Wi-Fi "Home Net"    │ Stable       │ ☑    │ │
│ │ Cafés    │ All Wi-Fi     │ Any other network   │ New each time│ ☑    │ │
│ │ Office   │ Ethernet 2    │ Router 00-11-22-…   │ 02-11-22-…   │ ☐    │ │
│ └──────────┴───────────────┴─────────────────────┴──────────────┴──────┘ │
│ [Add…] [Edit…] [Remove]   [Test on selected adapter]                     │
│ Agent: ● Running · last check 18:02 · "Wi-Fi uses its Home Net address"  │
└──────────────────────────────────────────────────────────────────────────┘
```

- **Rules tab:** list with on/off checkboxes. Add and Edit open the rule dialog (item 2). *Test* shows what the
  rule would do on the selected adapter right now, using the same engine as `omac rule test`.
- **Schedules tab:** name, adapter, when (At start-up / At sign-in / Every N minutes, hours or days), address style,
  *next run* and *last run*, and a *Run now* button.
- **Agent tab:** a status light (Not installed / Running / Stopped), Install, Remove, Start, Stop, the last check
  time and message, and the agent's recent actions (history filtered to rules and schedules).
- If the agent isn't installed when you save a rule, a bar offers *Turn on automation*.

### 2. Rule dialog in plain words  · M · backend exists

```
When  [ Wi-Fi (all Wi-Fi adapters)      ▼]  connects to
      (•) this network: Home Net   ( ) a Wi-Fi network named [        ]
      ( ) a network with router [                ]   ( ) any other network
use   (•) a private address that stays the same on this network
      ( ) a new random address every time it connects   style [Private ▼]
      ( ) this address  [02]-[11]-[22]-[33]-[44]-[55]
      ( ) the factory address
```

The "this network" choice is filled from the selected adapter's current Wi-Fi name or router. Style offers
Private (02-…), Random vendor, Same vendor as the card, and Looks like a brand (Apple, Samsung, Intel…).

### 3. One-click "Private address on this network"  · S · backend exists

A link under Change Now! on the Information tab: **Use a private address on this network**. It creates a stable
rule for the selected adapter and the network it is on, and offers to turn on automation. The fastest path to the
most useful feature, without opening the Automation window.

### 4. Pause automation  · S · small backend change

A safety valve for calls, games and captive portals: *Pause rules and schedules* for 1 hour, until restart, or
until resumed, from the Automation window and the tray. Backend: a `pausedUntil` field the agent honours.

### 5. Notifications for background changes  · M · new, desktop side only

The agent runs as SYSTEM and cannot show anything on your desktop. The tray app watches the history file and shows
a notification when the agent changes an address ("Wi-Fi now uses its Home Net address"), when it undoes a change
that broke the connection, or when an adapter refuses an address (with the reason). Off, errors only, or all.

## Priority 2: everyday comfort

### 6. Tray quick actions  · S · backend exists
- **New random address ▸** one entry per physical adapter.
- **Restore all** (already there), **Pause automation ▸**, **Automation…**
- The tray tooltip shows each adapter's current address and whether a rule controls it.

### 7. "Rule" and "Next change" in the connection list  · S
An optional column shows which rule controls the adapter ("Home Net · stable") or the next scheduled change
("every 6 h · 18:00"). A small mark flags an override the driver ignored.

### 8. Undo last change  · S · backend exists
Action → **Undo last change** (Ctrl+Z) and in the tray: puts back the address the adapter had before the most recent
change, from the history.

### 9. Driver verdict before you click  · S · backend exists
Under Change Now!, one line from the capability check, for example "This Intel Wi-Fi driver usually ignores address
changes. Windows' random hardware addresses are an alternative." Shown before the change, not only after it fails.

### 10. Retry button when Wi-Fi refuses an address  · S · backend exists
When a Wi-Fi change fails, the message offers **Try a private address (02-…)** instead of telling you to tick a box
and start over.

## Priority 3: nice to have

### 11. Saved addresses  · M · small new store
Name and keep addresses you reuse ("Console clone", "Address registered with ISP") and pick them from a list next to
the MAC boxes. Stored with the user's settings.

### 12. Better history window  · S
Filter by adapter and by source (you, a rule, a schedule, a preset), *Use this address again* on a row, and export
to CSV.

### 13. Keyboard shortcuts  · S
Ctrl+R new random address for the selected adapter, Ctrl+Shift+R restore it, F5 refresh (exists), Ctrl+Z undo.

### 14. Right-click menu on adapters  · S
Copy current address, copy factory address, copy as `omac set` command, open in Automation, show details.

### 15. Preview before applying a preset  · M
A short "what will change" list (address, IP, DNS, proxy: current → preset) before Apply.

## Suggested order

1, 2, 3 and 4 make scheduling usable from the app and give it an off switch. 5 makes background changes visible.
Then 6–10 as a batch of small wins. Saving 11–15 for after feedback on the first release.
