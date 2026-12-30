# Working on Router Watch

Read DESIGN.md before touching the look. The owner is not a programmer: explain in plain words, and ask before pushing.

## Publish an update
1. Make the change.
2. Raise `VERSION` (for example 3.0.0 to 3.0.1) and add a section with that number at the top of `CHANGES.md`. People see that text.
3. Run the tests below, then push to `main`. GitHub Actions builds, tests and publishes the release.
4. Check that the release exists with three files: `Router-Watch.zip`, `Router-Watch.js`, `update.json`.

PCs look every 6 hours and swap the new version in while the app is out of sight, or at once with *Update now*. iPhones fetch it when Router Watch is closed and use it the next time.

## Where things are
| File | What |
|---|---|
| `src/ui.html` | The screen, shared by the PC window, the phone page and the iPhone version |
| `src/Main.cs` | Start-up, install, window, tray, alerts, everything the page can ask for |
| `src/HuaweiRouter.cs` | Signs in and reads the router. `Allowed` is the full list of pages it reads |
| `src/RouterWindow.cs` | The app's own window |
| `src/RouterSettings.cs` | Everything that can change the router: Wi-Fi name and password, bands on or off, blocking. `Changes` is the full list |
| `src/PhoneServer.cs` | Serves the page to the PC's window and to phones. Tickets, PIN, who may do what |
| `src/Updater.cs` | Finds, checks and installs updates |
| `src/Names.cs` | Works out device names, brands and Android version from what devices announce |
| `src/Core.cs` | Saved data, network scan, Telegram |
| `iphone/app.js`, `iphone/api.js` | Scriptable shell, and the page's data source on iPhone |

## Rules that must hold
- Compile only against Microsoft's reference files, as build.sh does. Mono's own have extra functions that make the app crash on Windows (3.0.0 did).
- The app never changes the router by itself. A change needs the person's press and a confirmation, sends every other value back as the router showed it, sends nothing if a value is missing or unfamiliar, and counts as done only when the router shows it on reading again.
- Never open or embed the router's old website in the PC app. The owner wants Router Watch's own screens instead.
- A rejected password is never sent twice: the router locks itself.
- Passwords go only to a home address, and on iPhone only to the router model they were saved for.
- Phone access is off until turned on, and needs the PIN.
- The addresses in `src/Updater.cs` and `iphone/app.js` must keep pointing here, or installed copies stop updating.

## Tests (Linux: mono, xvfb, openbox, Python with Playwright)
`sh build.sh test`, then `bash test/go.sh` (whole app), `python3 test/update.py` (updating). `sh build.sh`, then `node test/iphone.mjs` (needs `test/fake_router.py 8099` running). They use a pretend router; Windows' own window and a real iPhone are not covered.
