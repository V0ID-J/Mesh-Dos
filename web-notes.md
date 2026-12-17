# Interface notes for tests

Everything below is an attribute `data-testid="..."`, unless it says otherwise. Use `[data-testid=NAME]`.
The page is ready when `html[data-ready="1"]`. The theme is in `html[data-theme]` (light, dark, dos-blue, dos-green, dos-amber).

Pages stay in the document when hidden. Several pages hold the same contact panel, so put the page in front: `.page-contacts [data-testid=act-map]`, `.page-chats [data-testid=act-trace]`.

## Running it without the app

Without `chrome.webview`, `js/mock.js` plays the app side (believable fake data, nothing leaves the PC). In the real app it is never loaded.
Options in the address: `?auto=1` start connected to the demo, `&calm=1` no live traffic, `&last=1` a radio is remembered, `&ble=0` Bluetooth off, `&fail=1` connecting fails, `&factory=1` radio on the factory frequency, `&empty=1` no contacts or messages, `&real=1` not marked as a demo, `&trace=3000` how long a trace takes, `&ui={"theme":"dos-blue","textSize":1.25}` saved interface choices.
`window.__mock` has `heard(['66','3f'])`, `incoming(conv, sender, text)`, `people`, `pushState({})`, `drop()` (connection lost) and `log` (commands received).
A message with the word "fail" gets no answer. Tracing "Hilltop Ames" gets no answer.

The walk through the real app: `.\tests\tour.ps1` (script `tests/tour.js`, pictures and `uitest.log` in `out/tour`). Every page, action, dialog and theme in demo mode, no window; a script error on the page, a failed step or a layout fault gives an exit code other than 0.

`out/webtest/run.ps1 -Steps <file> [-File]` runs a list of steps in a headless Edge and puts pictures in `out/webtest/shots`. `-File` opens the page with a file address.

## Start
start, start-connect, start-last, start-demo, start-offline, start-back, start-error, connecting, connect-cancel

Choosing a radio (start page and connect panel): radio-list, radio-row, connect-last, scan-empty, scan-error, scan-again

## Frame
shell, conn-chip, demo-label, open-search, nav-chats, nav-map, nav-contacts, nav-radio, nav-settings, unread-total, nav-shrink, page-chats, page-map, page-contacts, page-radio, page-settings

Connection: banner, banner-connect, connect-popover, connect-panel, connect-demo, disconnect

Messages on top: toast, dialog, dialog-close, confirm-ok, confirm-cancel

Search (Ctrl+K): palette-input, palette-list, palette-item

## Chats
conv-list, conv (`data-conv`, open one has `aria-current`), chat-search, chat-filter (buttons `data-value` all, unread, people, channels), new-chat, chats-empty, chats-none

thread, thread-empty, messages, msg (`data-id`, `data-state`: received, sending, sent, delivered, noack, failed), msg-state, retry, unread-line, load-older, jump-newest, msg-details

The list that scrolls is `.thread-scroll`.

composer, send, bytes-left, chat-back (small window), chat-details-btn, chat-details, chat-more, chat-menu, chat-clear

## Contact panel (chats, map and contacts)
contact-panel, panel-close, act-message, act-map, act-trace, act-more, contact-menu, menu-reset-route, menu-remove, copy-id, why-no-trace, trace-card (`data-state`: sending, waiting, done, noanswer, failed)

## Map
map-canvas, map-search, map-results, map-result (`data-key`), map-place, map-count, map-panel, zoom-in, zoom-out, map-locate, map-fit, map-live, map-offline, map-retry

map-layers, layers-panel, map-style (the choices have `data-style` auto, liberty, bright, positron, dark, fiord, plain), ov-names, ov-routes, ov-live, ov-rings

map-filter, filter-panel, type-person, type-repeater, type-room, type-sensor, map-within, filter-reset, map-legend, legend

open-coverage, coverage, coverage-region, coverage-show (opens meshmapper.net, do not press in tests), coverage-close

## Contacts
contact-list, contact (`data-key`), contact-search, contact-filter, contact-sort, sort-menu, contacts-refresh, contacts-empty, contacts-none, empty-to-radio

## Radio
radio-tab (buttons `data-value` radio, packets), radio-cards, radio-empty, radio-connect, preset-warning

card-advert, card-signal, card-radio, card-name, card-power, card-battery, card-beeper, card-clock, card-about

advert-near, advert-flood, stats, radio-preset, radio-preset2, radio-custom, radio-freq, radio-bw, radio-sf, radio-cr, radio-custom-ok, rename, name-input, name-ok, power, power-slider, power-ok, beeper, clock, reboot, radio-disconnect

Every change on the radio asks first: press confirm-ok after it.

Packets: packets, packet-list, packet-search, packet-way, packet-pause, packet-clear

## Settings
settings-look, settings-about and one `settings-<section>` for each section (buttons that jump there, hidden in a small window), theme-system, theme-light, theme-dark, theme-dos-blue, theme-dos-green, theme-dos-amber, text-size, set-compact, set-scanlines (DOS themes only), set-clock, set-sound, set-beep, set-flash, set-notify, set-history, set-autoclock, data-open, clear-all

## Keys
Ctrl+K search, Ctrl+1 to Ctrl+5 pages, Ctrl+F search on this page, F1 list of keys, Esc closes the top thing first.
