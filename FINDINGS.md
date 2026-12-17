# Open design findings (D01 to D25)

From the design review of 2026-12-15. Evidence paths are inside out/, which is not part of the source package.

Status 2026-12-16 (cloud round, page checked in a browser with web/js/mock.js, not yet built or run on Windows):
fixed D01 to D12, D14 to D18, D20 to D25. Open: D13 (one Tab stop per list) and D19 (header alignment).
D12 street names and shield removal could not be seen: the cloud machine had no access to the map server.

## D01 [major] web/js/pages/map.js overlays(): layer mesh-labels
Problem: A finished trace does not show the signal of every link. The dB label silently disappears when a name or chip is near it. The measured result is the whole point of a trace.
Evidence: round1_design/b-191152/light-trace-done.png and dos-blue-trace-done.png: the panel lists three links (-1.8, +3.5, +7.0/+7.5), but the map labels only two. The link 35 to 82 has no label. mesh-labels is added before the marker and name layers and has no icon-allow-overlap, so it is placed last and loses every collision.
Fix: Add mesh-labels as the LAST layer (after mesh-top) with layout {'icon-image':['get','img'],'icon-allow-overlap':['==',['get','k'],'db'],'icon-padding':2} if the expression is accepted. Otherwise split it into two layers: mesh-db (trace labels, 'icon-allow-overlap':true, on top) and mesh-ring-labels (may collide). If the two ends of a link are less than 70 px apart on screen, offset the label 16 px at right angles to the line.

## D02 [major] web/js/pages/map.js overlays(): order of mesh-name, mesh-top-name, mesh-node, mesh-top
Problem: Names are drawn straight over the id chips of other repeaters, so the id cannot be read. In a crowded city this ruins the best part of the MeshMapper look.
Evidence: b-191152/light-crowd-city.png: 'A very long repeater nam...' covers chip 0A near (656,570) and the chip near (768,90). 'Scarborough Bluffs 29' runs into chip 0B, and a long name sits on chip EA. MapLibre places symbols from the top layer down. The name layers are above the markers, so names are placed first, and the markers (allow-overlap) are then drawn under them.
Fix: Add the layers in this order: lines, mesh-dots, mesh-name, mesh-top-name, mesh-cluster, mesh-node, mesh-sel, mesh-top, mesh-labels. Markers then claim their space first and names avoid them. Remove 'icon-optional' from the name layout (it has no text, so it does nothing). Shorten the name limit in mapart.js name() from 150 to 120 px.

## D03 [major] web/js/app.js keys() Ctrl+1..5; web/js/pages/map.js select()/deselect(), els.panel
Problem: Keyboard focus is lost. After Ctrl+2, Ctrl+3, picking a map search result, or closing the map panel with Esc, focus is on the page body, with no ring and no announcement to a screen reader.
Evidence: d-191427/uitest.log: 'after Ctrl+2 BODY', 'after Ctrl+3 BODY', 'map pick BODY', 'map esc BODY'. The check els.main.contains(document.activeElement) is still true for the control on the page that was just hidden, so main is not focused. els.panel.focus() does nothing because the aside has no tabindex.
Fix: app.js: after go(), always call els.main.focus({preventScroll:true}) unless document.activeElement is inside PAGES[k-1].el and has client rects. map.js: create els.panel with tabIndex:-1 and add .map-panel:focus-visible{outline:2px solid var(--accent);outline-offset:-2px}. In deselect(), if the panel contained focus, move it to els.search when the contact was picked by search, otherwise to map.getCanvas().

## D04 [major] web/js/ui.js segmented(); map.js .style-grid; settings.js .theme-grid
Problem: Every radio group ignores the arrow keys, and each option is its own Tab stop. role=radio promises arrow keys, so keyboard and screen-reader users are misled, and Settings needs dozens of Tabs.
Evidence: uitest.log: 'layers open Automatic', then ArrowRight, then 'layers right Automatic' (no change). The Tab walk stops at All, Unread, People, Channels and at all six theme cards one by one. segmented() has no keydown handler and sets no tabIndex.
Fix: Add radioNav(box) to dom.js: the checked button gets tabIndex 0 and the others -1. ArrowRight/Down and ArrowLeft/Up wrap, focus and click the next option, and Home/End jump to the ends. Use it in segmented(), .style-grid and .theme-grid.

## D05 [major] web/css/dos.css --dos-road, --dos-road2, --map-route; map.js mesh-route-all
Problem: In the DOS themes the roads are brighter than the mesh. Saved routes look like faint roads, and city names are lost between bright lines. The map reads as a road map, not a radio map.
Evidence: a-190907/dos-blue-map-country.png and dos-amber-map-state.png. By calculation in blue, road #5c84fc on #0000a8 is about 3.9:1, while the route #a8a8a8 at 45 % opacity is about 1.9:1. In amber, road #8a5606 is about 3.1:1 and the route about 2.0:1.
Fix: DOS blue: --dos-road:#2848d0; --dos-road2:#1424b8; --map-route:#54fcfc. DOS amber: --dos-road:#5c3a04; --dos-road2:#362100; --map-route:#ffbe48. DOS green: --dos-road:#14552a; --dos-road2:#0b3416; --map-route:#62f587. In the DOS themes draw mesh-route-all at line-opacity .7. In recolour() raise text-halo-width from 1.2 to 2.

## D06 [major] web/js/pages/map.js source mesh-nodes (clusterRadius 34, clusterMaxZoom 10) and mapart.js cluster()
Problem: Two repeaters close together turn into an anonymous black '2'. The ids, which are what MeshMapper users look for, are gone even though there is room. The bubble looks like a repeater chip and says nothing about whether anything inside is alive.
Evidence: a-190907/light-map-country.png: 21 nodes with a '2' next to DEMO-POCKET and another at Omaha. b-191152/light-crowd-all.png: five bubbles with only 2 or 3 nodes each, and saved-route lines ending in empty space because their stops are inside bubbles.
Fix: src('mesh-nodes',{cluster:true,clusterRadius:26,clusterMinPoints:4,clusterMaxZoom:9,clusterProperties:{live:['+',['case',['get','live'],1,0]]}}) with live = heard within 24 h in nodeProps. Draw the bubble ring in --map-recent when live > 0, otherwise --map-stale, and put that state in the image id. Skip a saved-route line when either end is inside a cluster at the current zoom.

## D07 [major] web/js/pages/radio.js health()
Problem: The Radio page contradicts itself. A red banner says the radio is on the wrong frequency, while the card below shows a green check, 'You can hear the mesh' and 'Strong'. A beginner will believe the green check and do nothing.
Evidence: out/tour/light-57-factory-warning.png: 'Your radio is on the wrong frequency' above 'You can hear the mesh, Strong +12.0 dB'. health() looks only at st.recv and never at the frequency.
Fix: In health(), test the frequency first with the same check that shows preset-warning. If it is wrong, return status-line warn with 'Wrong frequency. You cannot hear the North American mesh.', and label the old numbers 'Before the change' or hide 'Last signal'. Also reset or ignore recv counts from before a radio.set.

## D08 [major] web/js/app.js drawChip() (els.demo.hidden = !st.demo); map.js me(); store.js line 132 (S.self = null)
Problem: When the demo connection ends, the DEMO label goes away but all the pretend people, chats and markers stay and look real. DESIGN.md says demo mode always shows the label. On the map your own radio also vanishes, so the route lines meet at an empty point.
Evidence: out/tour/light-82-chats-offline.png and light-83-map-offline.png: 'Not connected', demo chats and 21 demo markers, no DEMO label, and routes ending at Des Moines with no marker.
Fix: Keep S.dataDemo, set when demo data arrives and cleared only when another link loads its own data, and use els.demo.hidden = !(st.demo || S.dataDemo). Keep the last known self as S.lastSelf {name,lat,lon} and let me() return S.self || S.lastSelf. When offline, draw the self marker with fill --map-stale and the tip 'Your radio, not connected'.

## D09 [major] web/js/pages/map.js results() and els.search onfocus
Problem: Merely reaching the map search with Tab opens a list of every contact over the map. The user must then Tab through up to 30 rows before reaching the zoom, layers and filter buttons. The list stays open after focus leaves it.
Evidence: uitest.log 'TAB map': map-search, then 18 map-result rows in a row, and the 24-Tab walk never reached a map control. kb-map.png shows the list covering the map. It closes only on mousedown or Esc.
Fix: Open the list only when text was typed, on ArrowDown, or on a mouse click. Give the rows tabIndex:-1 (arrow keys already move through them). Add focusout on .map-search: if !els.left.firstChild.contains(e.relatedTarget), hide the results and set aria-expanded=false.

## D10 [major] web/js/mapart.js marker('repeater'); web/css/tokens.css light theme --map-recent, --map-stale, --map-new, --map-twin
Problem: On the light map the coloured edge of a repeater chip is too thin and dull. Healthy, stale, new and clashing repeaters look like the same black box at a glance. MeshMapper's strength is that this reads from across the room.
Evidence: a-190907/light-map-state.png and b-191152/light-crowd-city.png: the edge is 2 px in #35b56a or #98a1ac between a black fill and a white halo. 'Quiet' and 'heard' chips are hard to tell apart without zooming in. The dark theme is clearly better.
Fix: In marker() use w=30, hh=20 and edge width 3 instead of 2: outlined(x,p,k.chip,k[tone],3,k.chipLine). Reduce the light --map-chip-line to rgba(255,255,255,.7). Light tokens: --map-recent:#2fd07a; --map-stale:#aab3bd; --map-new:#ff6ec4; --map-twin:#ff4848. Give stale chips #c3cad2 text as a second cue.

## D11 [major] web/js/pages/map.js onHeard(), .map-live
Problem: The live-traffic pill cuts off the end of the path, which is the part that says how it reached you. With full repeater names it almost never fits.
Evidence: 'Heard: unknown › Cedar Rapids Rptr › Great Plains Hilltop Relay East › Hillto...' is cut in nearly every map picture at 1280 and 1600, for example a-190907/light-map-country.png and dark-map-country.png.
Fix: Use the ids already on the chips for the middle stops: 'Heard Lakeshore Lou › 57 › 35 › 82 › you'. Show the full name only for the first stop, shortId for the others, and '?' after a guess. Put the full names in the title. Render the stops as spans, with only the first one allowed to shrink (min-width:0; text-overflow:ellipsis).

## D12 [major] web/js/mapart.js recolour()
Problem: The dark and DOS maps show loose numbers (94, 35, 380, 401) with no road shield, because the shield picture is made invisible but its text stays. Next to chips that also hold two characters they look like data. At city zoom there are no street names at all.
Evidence: a-190907/dark-map-state.png: bare '94', '39', '75' and '57' across the map, beside chips 75 and 57. dark-map-toronto12.png shows only TORONTO, YORK and EAST YORK. In recolour() every symbol layer gets 'icon-opacity': 0.
Fix: In recolour(), remove symbol layers whose id matches /shield/ from s.layers, or keep them and draw a small outlined box as their icon. For street names, base the dark and DOS maps on 'liberty' or 'fiord' (recoloured the same way, shields removed), or add one symbol layer on source-layer transportation_name with minzoom 12, symbol-placement line, size 11 and colour text.

## D13 [minor] web/js/pages/chats.js bubble(); web/js/pages/contacts.js rows
Problem: Each message has three Tab stops (bubble, copy, details) and each contact has three. With a page of real history the message box is dozens of Tabs away.
Evidence: uitest.log 'TAB chats': bubble, Copy text, Message details, repeated for every message, before composer. 'TAB contacts': contact, Message, More, repeated for every row.
Fix: Use a roving tabindex: one bubble (the newest) and one .person-row have tabIndex 0, all others -1. Up and Down move between them (arrowNav exists for contacts; add it to els.msgs with '.bubble'). Give .msg-tools and .row-tools buttons tabIndex -1 unless their row is the current one, and reach them with ArrowRight. Add the keys to the F1 list.

## D14 [minor] web/js/ui.js popover() place(); web/css/shell.css max-width 639px
Problem: In a narrow window the legend lies over the bottom menu, so Map, Contacts and Radio are covered and the panel looks misplaced.
Evidence: c-191315/dark-480-legend.png: the popover runs from y 298 to 792 while the menu starts at 743. Only Chats and half of 'Settings' remain visible.
Fix: In place(), use const bottom = innerWidth < 640 ? document.querySelector('.nav-items').getBoundingClientRect().top : innerHeight, and use it instead of innerHeight in both limits. CSS at max-width 639px: .popover{max-height:calc(100vh - 8rem)}.

## D15 [minor] web/js/pages/map.js pad() and the mesh-name minzoom
Problem: 'Show everyone' and opening a contact frame the map badly. Markers end up under the search box or count pill, the selected name is half under the panel, and at 1280 px no contact names appear at all.
Evidence: light-map-country.png: the Dock Temp Sensor touches the count pill and only DEMO-POCKET has a name (names start at zoom 5.5), while at 1600 px the same button shows names. light-trace-done.png and kb-map-pick.png: 'illtop Repeater Ames' is cut by the panel.
Fix: pad(): return { top: 120, left: open ? 440 : 90, right: 110, bottom: 80 } for wide windows and left/right 80 for small ones. Set the mesh-name minzoom to 4. Collision already thins the names once D02 is done.

## D16 [minor] web/css/pages.css .conv[aria-current], .person-line:has([aria-current]); web/css/base.css .pal-row[aria-selected=true]
Problem: Small grey text on the selected row is just below WCAG AA in both modern themes.
Evidence: Contrast audit in c-191315 and d-191427: .preview, time, .grow small and .does on --select are 4.41:1 in light and 4.45:1 in dark. 4.5:1 is needed.
Fix: Add :is(.conv[aria-current], .person-line:has([aria-current]), .pal-row[aria-selected=true]) :is(small, time, .preview, .does){color:var(--text-2)}. That gives about 6.3:1 in both themes.

## D17 [minor] web/css/pages.css .row-tools .iconbtn
Problem: The message and '...' buttons in the contact list are so pale that they look disabled.
Evidence: c-191315/light-1600-contact.png: the icons have opacity .55, which is about 2.6:1 on white by calculation. Controls need 3:1.
Fix: Replace opacity:.55 with color:var(--text-3); opacity:1. On row hover and on focus use color:var(--text).

## D18 [minor] web/css/base.css button:disabled with .btn.primary; .dos .btn.primary
Problem: The Send button with an empty box is a washed-out coloured block with hard-to-read text. In DOS blue it is a muddy teal patch. It is on screen most of the time, so it should look calm, not broken.
Evidence: Send text measures 2.59 (light), 2.37 (dark), 2.65 (DOS blue) and 2.64 (DOS amber). WCAG exempts disabled controls, but see dos-blue-1600-chats.png and dark-1280-chat-details.png. The disabled Trace button is similar at 2.86.
Fix: .btn:disabled{opacity:1;background:var(--surface-2);border-color:var(--line);color:var(--text-3)} and the same for .btn.primary:disabled and .dos .btn.primary:disabled. Keep opacity .45 only for .iconbtn:disabled.

## D19 [minor] web/css/shell.css .pane-head, .pane-head.wide, .pane-tools; pages.css .cards, .settings-body
Problem: Page titles and search boxes jump when you change pages, and on wide windows the header does not line up with the content. This weakens the feeling of one application.
Evidence: At 1280 and 1600 px the title starts at x 233 (Chats, Contacts) or 241 (Radio, Settings), and at y 25 on Contacts but 30 elsewhere. The search boxes start at 229, 233 and 241. light-1600-radio.png: cards end at x 1409 but the Overview/Packets switch is at 1576.
Fix: Use one left edge of 1.25rem for .pane-head, .pane-head.wide, .pane-tools, .pane-tools.across, .cards, .packets .pane-tools and .pane-intro. Give .pane-head a fixed 3.5rem height with the h1 on one baseline, and move '23 contacts, room for 350' to the right of the title. Add .page-radio .pane-head.wide{max-width:76rem}.

## D20 [minor] web/css/dos.css .scan #scanlines
Problem: The scan lines are on by default and are strongest on small text and bright blocks. The DEMO label, badges and selected rows look like a drawing fault, and 12 to 13 px text gets harder to read.
Evidence: a-190907/dos-amber-map-state.png and c-191315/dos-blue-1600-contact.png: visible stripes through DEMO, the unread badge, the selected row and the switches. At 200 % scaling the 1 px lines are very sharp.
Fix: Use rgba(0,0,0,.07) instead of .16 and a period of 4px (0 1px, transparent 1px 4px). Set scanlines:false as the default in store.js and leave the switch in Settings.

## D21 [minor] web/css/shell.css, max-width 639px, .nav-item .badge
Problem: In narrow windows the unread number sits on top of the chat icon and hides half of it.
Evidence: c-191315/dark-480-list.png, dos-blue-480-contacts.png and b-191152/light-480-trace.png. With 11 unread the icon is hardly recognisable.
Fix: Use left:calc(50% + .5rem); top:0 and a separating ring: box-shadow:0 0 0 2px var(--bg). In DOS use box-shadow:none and left:calc(50% + .75rem).

## D22 [minor] web/js/pages/radio.js card-advert (advert-near, advert-flood); parts.js hopsText
Problem: Some wording is unclear or changes from place to place. The buttons 'Nearby' and 'Whole mesh' are not actions. The same fact is '1 repeater away' in the list and 'Through 1 repeater' in the panel.
Evidence: c-191315/light-1600-radio.png: the only filled blue button on the page says just 'Nearby'. light-1600-contact.png shows both wordings side by side for José (Peoria).
Fix: Labels: 'Announce nearby' and 'Announce to everyone'. Use one wording everywhere, 'Direct' and '2 repeaters away', in the contact list, the panel, the chat header and the message details.

## D23 [minor] web/js/pages/map.js drawCount(), empty state
Problem: With no contacts the map shows only a tiny grey pill, 'No contacts yet'. Contacts explains what to do in the same situation, but the map leaves a newcomer alone.
Evidence: d-191427/empty-map.png compared with empty-contacts.png. The pill is also disabled, so it cannot be clicked.
Fix: When !S.contacts.length, show a card in .map-left in the map-panel style: title 'Nobody on the map yet', text 'Radios appear here when they announce themselves with a location.', and a button 'Announce my radio' that opens the Radio page (when offline: 'Connect my radio'). Hide the pill meanwhile.

## D24 [minor] web/css/base.css #toasts
Problem: Message notices sit across the border between the menu and the page. On the map they cover the lower left of the map and come close to the scale, which looks accidental.
Evidence: a-190907/light-map-state.png, b-191152/light-crowd-city.png and out/tour/light-35-rings.png: the notice runs from x 12 to 380 over the edge at 217.
Fix: Place notices inside the page area: #toasts{left:calc(var(--nav-w,13.5rem) + .75rem); bottom:.75rem}, with --nav-w set to 4rem for data-nav=icons. On the map use bottom:3rem so the scale stays visible. On Chats use bottom:5rem so the message box stays free.

## D25 [minor] web/css/map.css .s-auto; web/js/mapart.js tagLabel() for distance rings
Problem: Two small map details break the picture. In DOS themes the 'Automatic' style card shows a modern blue and black map that is not what you get. Distance ring labels use the same heavy black chip as repeaters and trace results, so '5 mi' looks like a node.
Evidence: c-191315/dos-amber-1280-layers.png and dos-blue-480-layers.png (Automatic swatch). out/tour/light-35-rings.png ('5 mi' and '10 mi' chips, with a live line running through them).
Fix: .dos .s-auto{--k0:var(--map-bg);--k1:var(--dos-water);--k2:var(--dos-road)}. Draw ring labels as plain text with a halo, using name(text) in --accent instead of tagLabel, and put them at the lower right of the ring (index 27 of the circle, 135 degrees) instead of due north.
