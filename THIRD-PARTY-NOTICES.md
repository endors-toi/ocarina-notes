# Third-party notices

Ocarina Notes is licensed under the [GPL-3.0](LICENSE). The released `OcarinaNotes.exe` is
self-contained: it bundles the components below, each under its own licence.

The app icon (`app.ico`) and `icons/hole.png` are original work for Ocarina Notes, under the
project's licence.

### .NET (MIT)

The runtime the companion runs on, bundled whole, with Windows Forms for its windows, ASP.NET Core
for the local stand-in server, and System.Text.Json. Version 9.0.

- https://github.com/dotnet/runtime
- https://github.com/dotnet/winforms
- https://github.com/dotnet/aspnetcore
- License: https://github.com/dotnet/runtime/blob/main/LICENSE.TXT
- Notices for what the runtime itself includes: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT

### Google.Protobuf (BSD-3-Clause)

Reads and writes the messages the game exchanges with the stand-in, and Global Play Data's
records. Version 3.36.2.

- https://github.com/protocolbuffers/protobuf
- License: https://github.com/protocolbuffers/protobuf/blob/main/LICENSE

### ZstdSharp.Port (MIT)

Decompresses the game's files, read from the player's own install. Version 0.8.8.

- https://github.com/oleg-st/ZstdSharp
- License: https://github.com/oleg-st/ZstdSharp/blob/master/LICENSE

### BepuPhysics and BepuUtilities (Apache 2.0)

The physics of the rupees on ZELDA NOTES Co.'s counter. Version 2.4.0.

- https://github.com/bepu/bepuphysics2
- License: https://github.com/bepu/bepuphysics2/blob/master/LICENSE.md

### Vortice.Windows and Vortice.Mathematics (MIT)

Direct3D 11 for drawing ZELDA NOTES Co.'s counter: Vortice.Direct3D11, Vortice.D3DCompiler,
Vortice.DXGI and Vortice.DirectX 3.8.3, with Vortice.Mathematics 2.1.0.

- https://github.com/amerkoleci/Vortice.Windows
- https://github.com/amerkoleci/Vortice.Mathematics
- License: https://github.com/amerkoleci/Vortice.Windows/blob/main/LICENSE
- License: https://github.com/amerkoleci/Vortice.Mathematics/blob/main/LICENSE

### SharpGen.Runtime and SharpGen.Runtime.COM (MIT)

The interop layer Vortice is built on. Version 2.4.2-beta.

- https://github.com/SharpGenTools/SharpGenTools
- License: https://github.com/SharpGenTools/SharpGenTools/blob/main/LICENSE.txt

### Not bundled

Grpc.Tools is used only to build the project. Direct3D 11 and the D3D compiler are Windows' own.

### The game

No game file and no art of the game's is included, in the executable or in this repository.
Everything of the game's that Ocarina Notes shows is read from the player's own install while it
runs. Ocarina Notes is a fan project, not made or endorsed by Nintendo.
