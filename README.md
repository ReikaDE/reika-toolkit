# reika-toolkit

Part of [Reika DE](https://github.com/ReikaDE), a Wayland desktop environment.

The .NET libraries under Reika's shell and applications, on Avalonia with
Reika's own Wayland backend (`ReikaDE.Avalonia.Wayland`, from
[ReikaDE/Avalonia](https://github.com/ReikaDE/Avalonia)).

| Folder | What |
| --- | --- |
| `src/Reika.UI` | How a Reika program starts (`UseReika()`), and waiting for outputs |
| `samples/Reika.Gallery` | The gallery: every control of the toolkit (not packaged) |
| `tests/Reika.UI.Tests` | Unit tests, and tests against `reika-comp` headless |

## Rules for programs

- **Start with `UseReika()`.** A program does not reconnect to a
  compositor, and exits with status 0 when the compositor goes away; the
  session starts it again with the next one. A Wayland protocol error still
  ends it with an error.
- **Wait for the outputs** (`ReikaScreens.WhenKnownAsync`) before deciding
  anything per output, and decide nothing from `Screen.Scaling` (always 1 on
  Wayland, where scale is per window) or `Screen.Bounds`.

## Building

Requires [`just`](https://github.com/casey/just), the .NET 10 SDK, and, for
NativeAOT, `clang` and `lld`. The fork's package comes from a local feed:
`just avalonia-feed` in `reika-epoch` builds it into
`../Avalonia/artifacts/reika-feed`, or set `REIKA_FEED` to another folder.

```sh
just build
just test
just lint
just aot    # the gallery with NativeAOT, failing on any warning
```

The tests against the compositor start `reika-comp` headless, in folders of
their own and without a session bus. They use the release build in the
`reika-comp` checkout beside this one, or `REIKA_COMP`, and are skipped
without one.

See `CONTRIBUTING.md` for the rules every Reika repository follows.

## License

`MIT`, see `LICENSES/`.
