# NASCAR Rumble Recomp Android — Spike 1

Go/no-go spike for true native static recompilation on Android (phone-first, no PC).

The spike app (`com.wanz.recompspike`) generates ~6 MB of **synthetic** C#
shaped like recomp output (2,000 functions, switch dispatch, struct state),
compiles it on-device with Roslyn to IL, loads the assembly, and executes it
under JIT — measuring generation time, compile time, load/JIT time, and memory.

**No game data anywhere**: no ROM, disc image, BIOS, assets, logos, or
generated game code. The real port will read only the user's own legal disc
on their phone; generated code never leaves the device.

Build: GitHub Actions (`.github/workflows/build.yml`), .NET 10 Android,
arm64-v8a, trimming/AOT off (JIT required).
