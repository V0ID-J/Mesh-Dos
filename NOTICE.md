# Credits and third-party notices

MESHDOS is Copyright (C) 2026 Jay (jkops97) and licensed under the GNU General Public License v3.0 (see [LICENSE](LICENSE)). The third-party parts below keep their own licenses.

## MeshCore

MESHDOS is a spin-off of the MeshCore project. It was built using the open-source
MeshCore code downloaded from GitHub: https://github.com/meshcore-dev/MeshCore

The radio protocol code in `src/core` (frame layouts, packet types, companion
commands) was written from MeshCore's source, mainly
`examples/companion_radio/MyMesh.cpp` and `src/Packet.h` / `src/Packet.cpp`.
MESHDOS talks to radios running MeshCore firmware and is not an official
MeshCore product.

MeshCore is licensed under the MIT License:
Copyright (c) 2025 Scott Powell / rippleradios.com.
Full text: [third_party/MeshCore-LICENSE.txt](third_party/MeshCore-LICENSE.txt)

## MapLibre GL JS (bundled in `web/vendor/maplibre`)

Copyright (c) 2023, MapLibre contributors. BSD 3-Clause License.
Contains code from mapbox-gl-js v1.13 and earlier, Copyright (c) 2020, Mapbox,
BSD 3-Clause License.
Full text: [web/vendor/maplibre/LICENSE.txt](web/vendor/maplibre/LICENSE.txt)
https://github.com/maplibre/maplibre-gl-js

## Microsoft Edge WebView2 SDK (bundled in `lib`)

`Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll`,
`WebView2Loader.dll`. Copyright (C) Microsoft Corporation. BSD 3-Clause style license.
Full text: [lib/WebView2-LICENSE.txt](lib/WebView2-LICENSE.txt)

## Map data and services (used online, not bundled)

- Map styles and tiles: OpenFreeMap (https://openfreemap.org), built on OpenMapTiles.
- Map data: © OpenStreetMap contributors, available under the Open Database
  License (ODbL). https://www.openstreetmap.org/copyright
- Coverage view: MeshMapper (https://meshmapper.net), shown in an embedded frame
  only when the user opens it. MeshMapper content belongs to its owners.

The map shows these attributions on screen (MapLibre attribution control), and Settings > Credits lists MeshCore, MapLibre, OpenFreeMap/OpenMapTiles and OpenStreetMap.
