# MESHDOS v3: messaging (contracts). Read V3-PLAN.md first, its hard rules apply.

## What goes over the air (plain text unless noted, so other apps can read it)
- Mention: `@[Name]` inside the text (the MeshCore convention).
- Reply: `@[Name] >first words of the quoted message` + newline + the answer. Quote: at most 24 characters, cut with an ellipsis, newlines as spaces. Parsed with ^@\[([^\]\n]{1,40})\] ?>([^\n]{0,60})\n([\s\S]+)$ . Nothing else marks a reply; a click on the quote jumps to the newest earlier message of that sender that starts with those words, if it is loaded.
- Location: text containing `My location: 48.38200, -89.24600` (lat, lon, 5 decimals). Any message with such a pair (valid ranges, at least 3 decimals each) shows a small card that opens the Map page at that place. Never a link.
- Contact card: `meshcore://contact/add?name=Dana+Smith&public_key=<64 hex>&type=1` (type 1 person, 2 repeater, 3 room, 4 sensor; name url-encoded). Public key only. Shown as a card with name, type, short id and an Add button (asks first). Never a link. Must fit the byte limit: shorten the name if needed.

## C# API (src\core)
ISession gets:
  Retry(c, m) also repeats own CHANNEL messages that are in state Sent ("Send again"); a new timestamp makes it a new packet.
  void RoomLogin(Contact c, string password, Action<bool, string> done);   // CMD_SEND_LOGIN 26: [26][key32][password, max 15 bytes]; answer 6 (tag u32 at 2, timeout ms u32 at 6), then push 0x85 [85][admin][prefix6]... or 0x86 [86][0][prefix6]; no push in time = "no answer". Password never logged, kept or shown.
  void RoomLogout(Contact c, Action<bool, string> done);      // 29 + key32
  bool RoomOpen(Contact c);                                   // logged in during this connection
  void AddContact(byte[] key32, string name, ContactType type, Action<bool, string> done);   // CMD_ADD_UPDATE_CONTACT 9: [9][key32][type][flags 0][path_len 0xFF][path 64 zero][name 32][last advert u32 0]; refuses own key and contacts already on the radio; afterwards the contact is in Contacts
RoomVault (src\app\RoomVault.cs): passwords the owner asked to remember, data\rooms.json, encrypted for this Windows user with ProtectedData (System.Security.dll, reference already in build.ps1). new RoomVault(string dir); bool Has(string keyHex12); string Get(string); bool Set(string, string); void Remove(string). Null dir = memory only. Never throws, never logs.

## Bridge commands (page side calls these; C# Bridge.cs by the lead, mock.js by the demo worker)
  chat.retry { conv, id } also for own channel messages in state sent
  chat.read { conv } or { all: true }
  room.login { key, password?, remember } -> ok/text             no password = use the remembered one
  room.logout { key }      room.forget { key }                   forget = delete the remembered password
  contact.add { key (64 hex), name, type: person|repeater|room|sensor } -> ok/text
  contacts[] get room: null or { open, saved }
S.ui.muted = { convId: true }; muted chats make no sound, notice or taskbar flash (a mention of me still does).