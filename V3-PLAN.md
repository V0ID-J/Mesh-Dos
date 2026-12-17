# MESHDOS v3: rules and contracts for everyone working here

Work only in <work folder>\mesh-app-v3. Read DESIGN.md and web-notes.md for the app itself.

## Hard rules (from the owner, never break)
- Never open a serial/COM port. Never flash, erase, factory-reset. Never connect to a real radio: demo only.
- Start MESHDOS.EXE only with /SELFTEST or /UITEST and only from the PowerShell tool (Git Bash mangles the options and opens a real window). No window may appear.
- Never touch MESHDOS-New, mesh-app-next, mesh-app, dos-app, meshcore or any backup, and no data\ folder outside out\.
- Never show, log or store channel secrets, the Bluetooth PIN, passwords or private keys. Never decrypt payloads. Saved chats: append-only.
- Radio text (names, messages) is untrusted: textContent only (h() does that), never innerHTML, never a URL or a selector.
- No new network hosts, do not touch the CSP or NetPolicy. No libraries, downloads, installers, git commits, CLAUDE.md.
- Page text: plain American English for a non-technical owner. C# 5 and .NET 4.8 only (no $"", ?., nameof, expression bodies, out var).
- Edit ONLY the files you own. Need a change in another file? Put it in your report as an exact snippet. The lead merges.
- Self-tests must keep passing (1288 at the start). No fudging: say what you did not check.

## Files of the lead
web\index.html, web\js\{app,store,bridge,parts,palette}.js, web\js\pages\{map,mapview,settings}.js, web\css\{map,shell,dos}.css, src\app\{Bridge,SelfTest}.cs, build.ps1, tests\tour.js

## How to test
- Page only: write a script like tests\try-smoke.js, run .\tests\try.ps1 -Name <yours> -Script tests\try-<yours>.js (uses web\ directly and the exe in out\app). Pictures: out\try-<yours>\*.png, look at them with Read. Helpers in src\app\UiTest.cs, good examples in tests\tour.js. Limit 5 minutes per run. Other people's half-finished page files can break a run for a moment: wait a little and retry, do not repair them.
- C#: .\build.ps1 -Dir out\c-<yours> builds into your own folder. Then Start-Process out\c-<yours>\MESHDOS.EXE -ArgumentList '/SELFTEST','"<full path>"' -PassThru, WaitForExit. NEVER build into out\app. If the build fails in a file that is not yours, wait and retry.

## Page building blocks
dom.js h(), icon(), iconBtn(), keyed(), redraw(), arrowNav(), reducedMotion(); ui.js segmented(), popover(), toggle(), empty(), confirm(), dialog(), toast(); parts.js avatar(), startTrace(), openChat(), showOnMap(), snrBadge(), nodeName(), fact(); format.js distance(), km(), ago(), grade(), typeName, plural(); store.js S, subscribe(topics, fn), saveUi(topic), onEvent, isReady, isOffline; nav.js go().
A page module exports init(el) (once), show(params), hide(), and optionally resize(), find() (Ctrl+F), escape() (true when it closed something), themed() (theme changed).
Colors: only the CSS variables of web\css\tokens.css and dos.css (read in canvas with css() from theme.js, again after themed()). Themes: light, dark, dos-blue, dos-green, dos-amber. In the green and amber themes colors are nearly the same, so never rely on color alone. The CSP allows no inline style attributes: use classes, or the h() prop vars.
Every control: name, visible focus, keyboard use, data-testid. Works at 1280x800 and 480x800.

## Link book (event "reach", S.reach, topic 'reach')
S.reach is a Map 'A-B' -> { a, b (12 hex keys, a < b), first, last (unix seconds, null = time not known), times, snr (last measured dB or null), best (dB or null), src: ['heard'|'route'|'trace'], guess: bool }. Positions and names are looked up in S.contacts by key; the own radio is S.self (keyHex first 12 digits) or S.lastSelf ({name,key,lat,lon}). Command reach.clear {}.
Meaning of sources: heard = consecutive stops of an overheard packet; route = saved on the radio, time not known unless it changed while we watched; trace = measured.
guess = true until the link was seen at least once with both ends certain.
Demo links live in memory only and never mix with real ones.

## C# link book (src\app\ReachBook.cs, used by Bridge.cs)
public sealed class ReachLink { public string A, B; public uint First, Last; public int Times; public double? Snr, Best; public int Src; public bool Guess; }   // First/Last 0 = not known. Src bits: 1 heard, 2 route, 4 trace
public sealed class ReachBook {
  public const int MaxLinks = 4000;
  public ReachBook(string dir);                // loads <dir>\reach.json; null = memory only, nothing is ever written
  public void ObserveHeard(IList<RouteStop> stops, string fingerprint, double snr, uint now);   // sender side first, this radio last; snr belongs to the last link only
  public void ObserveRoute(string radioKey, string contactKey, IList<RouteStop> route, uint now);   // called up to 8 times a second for every contact: must be cheap when nothing changed
  public void ObserveTrace(IList<RouteStop> stops, IList<TraceLink> links, uint now);           // finished trace, link i joins stop i and i+1
  public List<ReachLink> TakeChanges();        // new and changed links since the last call
  public List<ReachLink> All();
  public void Clear();
  public void Tick(long nowMs);                // saves when there are changes, at most once a minute
  public void Save();                          // saves now when there are changes; never throws
}