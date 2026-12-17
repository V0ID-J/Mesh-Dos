# MESHDOS

MeshCore-compatible companion app for Windows 11 (portable). C# WinForms host with a WebView2 page.

MESHDOS is a spin-off of [MeshCore](https://github.com/meshcore-dev/MeshCore) and was built using MeshCore's open-source code from GitHub (MIT License, Copyright (c) 2025 Scott Powell / rippleradios.com). It is not an official MeshCore product. See [NOTICE.md](NOTICE.md) for all credits and licenses.

- Build: `.\build.ps1` (output goes to `out\`, which is not committed)
- Design and safety rules: [DESIGN.md](DESIGN.md)
- Handoff notes: [HANDOFF.md](HANDOFF.md)

Never commit `data\` folders (chat history) or build output.
