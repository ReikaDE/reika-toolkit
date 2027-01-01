# reika-toolkit

Part of [Reika DE](https://github.com/ReikaDE), a Wayland desktop environment.

The .NET libraries under Reika's shell and applications, on Avalonia with
Reika's own Wayland backend (`ReikaDE.Avalonia.Wayland`, from
[ReikaDE/Avalonia](https://github.com/ReikaDE/Avalonia)).

| Folder | What |
| --- | --- |
| `src/Reika.UI` | How a Reika program starts (`UseReika()`), waiting for outputs, the theme (`ReikaTheme`, from the installed Reika theme), and Reika's controls |
| `src/Reika.Config` | Layered TOML settings, read as `reika-comp` reads them; atomic writes; change notification |
| `src/Reika.Localization` | Fluent catalogs, live language switching, `{l:Tr}`, and the pseudo-locale `qps-ploc` |
| `src/Reika.Localization.Generator` | The typed `Strings` class from each project's catalogs, and the RKL analyzers |
| `src/Reika.Shell.Surfaces` | Shell surfaces (panels, launchers, notifications) as windows, one per output by name and following hot-plug (`PerOutput`), live window previews (`WindowPreview`), the windows, the desktops, the window switcher, and the menu of snap layouts (`ShellWindows`), what was copied lately (`ShellClipboard`), and the session lock (`ShellLock`) |
| `src/Reika.Services` | Desktop services over D-Bus, without UI. The tray host (`TrayHost`): StatusNotifierItems and their menus, with time limits on every call, so a program that hangs or answers garbage is a state, not a stuck panel. Networks (`NetworkService`, through NetworkManager), airplane mode (`RadioSwitch`), `Tailscale`, Bluetooth with pairing (`BluetoothService`, through BlueZ), the time zone and network time (`TimeService`, through systemd), the computer's users and your password (`AccountService`, through accountsservice; `PasswordChange`, through `passwd`), and fingerprints (`FingerprintService`, through fprintd) |
| `samples/Reika.Gallery` | The gallery: every control of the toolkit, a panel on each output (`--panel`) with the tray (`--tray`, `--tray-bus ADDRESS`), and a lock (`--lock`) (not packaged) |
| `tests/*` | Unit tests, and tests against `reika-comp` headless |

## Rules for programs

- **Start with `UseReika()`, and run with `RunReika(args)`** in place of
  `StartWithClassicDesktopLifetime`. To end from elsewhere, use
  `ProcessEnd.Now(status)`, not `Environment.Exit`: both end the process
  without the libraries' exit handlers, which crash it when a thread is
  still drawing. Nothing runs afterwards, so save and stop things before.
  A program does not reconnect to a
  compositor, and exits with status 0 when the compositor goes away; the
  session starts it again with the next one. A Wayland protocol error still
  ends it with an error.
- **Add `ReikaTheme`** to the application's styles, and call
  `Appearance.Follow()` to follow the user's theme while running. The
  theme is the one `reika-comp` uses (`[appearance] theme` in
  `comp/config.toml`, or `REIKA_THEME`), read from `REIKA_THEME_DIR`,
  `XDG_DATA_HOME/reika/theme`, or `XDG_DATA_DIRS/*/reika/theme`; without
  one, the built-in Night. Use its resources (`Reika.Brush.Cyan`,
  `Reika.Type.Body.Size`, …) rather than colors and sizes of your own.
- **Wait for the outputs** (`ReikaScreens.WhenKnownAsync`) before deciding
  anything per output, and decide nothing from `Screen.Scaling` (always 1 on
  Wayland, where scale is per window) or `Screen.Bounds`.
- **Shell surfaces go by output name.** `ShellOutputs` knows the outputs
  before any window exists and follows hot-plug; `PerOutput` keeps one
  `ShellWindow` (or lock window) on each. The compositor offers layer
  surfaces to every program, but the session lock only to programs listed
  under `[privileged]` in its settings.

- **No text shown to the user in code.** It goes in
  `i18n/en-US/NAME.ftl` (Fluent), with translations in `i18n/LOCALE/`;
  the build embeds them and generates a `Strings` class. Analyzer RKL100
  flags a string literal given to `Text`, `Title`, `Content`, and the like;
  RKL001 to RKL005 report translations that are missing, extra, use other
  variables, or are not Fluent.

## Building

Requires [`just`](https://github.com/casey/just), the .NET 10 SDK, and, for
NativeAOT, `clang` and `lld`. The fork's package comes from a local feed:
`just avalonia-feed` in `reika-epoch` builds it into
`../Avalonia/artifacts/reika-feed`, or set `REIKA_FEED` to another folder.
The tray's tests start a private `dbus-daemon` (from `dbus`), which starts
no other program; tests that run under `reika-comp` headless need a
`reika-comp` build beside this checkout (or `REIKA_COMP`), and are skipped
without one.

```sh
just build
just test
just lint
just aot    # the gallery with NativeAOT, failing on any warning
```

The settings tests also run the cases in `reika-epoch/tests/config`, shared
with `reika-comp`: from the `reika-epoch` checkout beside this one, or
`REIKA_EPOCH`; CI checks it out as `.reika-epoch`.

The tests against the compositor start `reika-comp` headless, in folders of
their own and without a session bus. They use the release build in the
`reika-comp` checkout beside this one, or `REIKA_COMP`, and are skipped
without one.

See `CONTRIBUTING.md` for the rules every Reika repository follows.

## License

`MIT`, see `LICENSES/`.
