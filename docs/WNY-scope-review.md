# Regions (scopes) in the Western New York mesh: what is solid, what leaks, what would help

A note for the WNY MeshCore group, 17 December 2026.

**How this was checked.** The group's pages and MeshCore's own posts were read on 17 December 2026. The behavior was then checked in the source code of MeshCore firmware v1.19.0. Nothing was tested on the air, and no repeater was touched. File and line numbers are from one copy of the v1.19.0 source and can be a few lines off in another copy.

## The short version

1. **The region setup is built correctly.** The command on the WNY page is valid and does what it is meant to do.
2. **The main leak is traffic without any region, not the regions themselves.** The page tells people to leave Public unscoped. A repeater with the WNY setup passes every unscoped message on, wherever it came from, for up to 64 hops. That includes Canadian Public traffic.
3. **MeshCore has a setting made for this:** `set flood.max.unscoped 3`. It keeps local unscoped messages working and stops the far-traveled ones. The WNY pages do not mention it.

## What the group's command really does

```
region def na|* us|* east|* northeast|* us-ny|* wny|* onny|*
region save
```

| Question | Answer | Where |
|---|---|---|
| Is it valid? | Yes. It is the "flat list" form from MeshCore's manual. | docs/cli_commands.md 928-932 |
| What does `\|*` mean? | "After this name, go back to the top level." It does not mean "allow" or "everywhere". | docs/cli_commands.md 902, CommonCLI.cpp 892-895 |
| Is flooding allowed for each name? | Yes, `region def` switches it on for each one. | CommonCLI.cpp 888-890 |
| Is the list flat or nested? | Flat: all seven sit side by side. | CommonCLI.cpp 912, 892-895 |
| Does flat or nested matter? | Not for forwarding. A repeater compares a packet with each region in its list and never looks at parents. A repeater with only `wny` does not pass on `us-ny` traffic, so listing every name, as the group does, is right. | RegionMap.cpp 190-206 |
| Does it remove older regions? | No. A region from an earlier setup stays and keeps working. Check with `region`, then use `region remove <name>`. | docs/cli_commands.md 906 |

## What a WNY repeater passes on

With exactly the setup above and everything else at its default:

| Traffic | Passed on? | Why |
|---|---|---|
| Scoped wny, us-ny, northeast, east, us, na or onny | Yes | The name is in the list. RegionMap.cpp 190-206 |
| Scoped can, on or yyz (Canada, Ontario, Toronto) | **No** | Not in the list. simple_repeater/MyMesh.cpp 685-686 and 568-571 |
| **Unscoped, from anywhere** | **Yes, up to 64 hops** | Unscoped traffic is allowed unless someone switches it off. RegionMap.cpp 48, MyMesh.cpp 687-692 and 1043 |
| Announcements (adverts) | Yes, up to 8 hops | MyMesh.cpp 1044, RoutingPolicy.h 21 |

## Why someone in WNY still hears a lot of Canada

Regions limit which repeaters pass a message on. They do not filter what a radio hears: the firmware for personal radios has no such filter (companion_radio/MyMesh.cpp 468-472). So Canadian messages can arrive in these ways:

1. **Unscoped Public traffic.** This is the widest opening. The WNY page says to leave Public unscoped "so it reaches every repeater", and MeshCore's post says most apps send without a region by default. WNY repeaters pass all of it on.
2. **Shared regions.** Both the WNY list and the Toronto (GTA) list contain `onny` and `na`. Anything sent with those two crosses the lake. The GTA page says this is the purpose of `onny`.
3. **Old repeaters.** MeshCore says scoped messages "leak" into other regions through repeaters older than firmware 1.10. The WNY pages do not name a minimum version for regions.
4. **Straight over the water.** A radio with a clear view can hear a repeater on the other side directly. No setting on a WNY repeater changes that.

This note cannot say how much each one adds. That has to be measured.

## What would make it better

**1. Limit how far unscoped messages travel.** On each WNY repeater:

```
get flood.max.unscoped
set flood.max.unscoped 3
```

MeshCore's manual suggests this very value, so that local unscoped messages still spread "while preventing noisy neighbors from flooding a local region" (docs/cli_commands.md 746-756). With 3, a repeater passes an unscoped message on only if fewer than three repeaters carried it before (RoutingPolicy.h 17-19). The setting is in v1.19.0. If `get` gives an error, the firmware is older.

Know the trade-offs before doing it:
- It also limits #emergency and Public, because both are unscoped. Agree on the number together, and try it on a few repeaters first.
- Canadian messages that reach WNY in one or two hops still get in.
- Private messages to someone without a known route, and their receipts, are limited too when they are sent without a region.

**2. Do not use `region denyf *` for now.** It blocks all unscoped traffic, including Public and #emergency. MeshCore's January 2026 post says it is "NOT advised at this stage".

**3. Put everyday local talk on #wny with the region wny.** That is already the plan on the channels page. It works only if people use it, so it helps to point newcomers there and keep Public for saying hello.

**4. Give repeaters a default region.** Without one, a repeater sends its own far-reaching announcements unscoped (simple_repeater/MyMesh.cpp 1169-1173). For example:

```
region default us-ny
```

This needs firmware 1.15 or newer and saves by itself (CommonCLI.cpp 970-990). MeshCore's April 2026 post recommends a large region for this.

**5. Think about Meshcore716.** The channels page gives it the region us-ny, so every repeater in the state that carries us-ny passes it on. If it is meant for the 716 area, `wny` fits better.

**6. Write a minimum firmware on the page.** At least 1.10 for regions, 1.15 for a default region. Newer is better.

**7. Clear up two details on the pages.**
- The path hash mode differs: WNY uses mode 1 (2 bytes) and the GTA uses mode 2 (3 bytes). MeshCore's FAQ says repeaters older than 1.14 silently drop messages with larger path hashes (docs/faq.md 310). That is one more reason to ask for updates.
- The repeater guide recommends announcing every 120 minutes and 6 hours, but its commands set 240 and 24.

## What is good and should stay

- The flat list with every level named. It is the correct way, because nesting does nothing for forwarding.
- Leaving out `can`, `on` and `yyz`. Canadian traffic scoped to those stops at WNY repeaters.
- `onny` as one agreed bridge between the two sides.
- Public names that everyone can look up.

## Good to know

- **Regions are not security.** The key of a region is made from its name, so anyone can use any name (TransportKeyStore.cpp 37-50). They keep the air tidy. They do not keep anyone out.
- A packet carries only a 16-bit code for its region, not the name (TransportKeyStore.cpp 4-18). By chance, about 1 in 65,000 packets can match the wrong name.

## How to check on your own repeater

```
region
region list allowed
get flood.max.unscoped
region default
```

## Sources

- https://wnymeshcore.org/region-settings
- https://wnymeshcore.org/region-settings/channels
- https://wnymeshcore.org/region-settings/gta
- https://wnymeshcore.org/guides/repeater-setup
- https://blog.meshcore.io/2026/01/20/region-filtering
- https://blog.meshcore.io/2026/04/17/default-scope
- MeshCore v1.19.0 source: `src/helpers/RegionMap.cpp`, `src/helpers/CommonCLI.cpp`, `src/helpers/RoutingPolicy.h`, `src/helpers/TransportKeyStore.cpp`, `examples/simple_repeater/MyMesh.cpp`, `examples/companion_radio/MyMesh.cpp`, `docs/cli_commands.md`, `docs/faq.md`