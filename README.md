<p align="center"><img src="assets/thumb.png" alt="Transcode Control" width="640"></p>

# Jellyfin Transcode Control

A Jellyfin **12.4** plugin that gives administrators rule-based control over when the server may transcode.

Jellyfin's built-in settings only let you allow or deny transcoding per user, and cap the bitrate for remote clients. Transcode Control lets you write rules that look at **who** is playing, **from where**, and **what** they are playing. Each rule then decides how much work the server may do.

## What a rule can match

All conditions you set must match (AND). Conditions left empty are ignored. If no rule matches, the *default action* applies.

| Condition | Notes |
|---|---|
| Network | Any / Local / Remote. Uses the LAN networks from *Dashboard → Networking*. |
| IP addresses / CIDR ranges | IPv4 and IPv6, e.g. `10.8.0.0/24, 2001:db8::/32`. Can be inverted ("not in list"). |
| Client or device name | Case-insensitive substring, e.g. `Roku, Infuse`. |
| Users | Pick from the user list (none selected means everyone). |
| Libraries | Pick from your libraries. |
| Media type | Video / Audio. |
| File size | Min / max in MB (1 MB = 1,048,576 bytes). |
| Source bitrate | Min / max in Mbps. |
| Video height | Min / max in pixels (2160 = 4K). |
| Video codec | e.g. `hevc, av1`. |

If a rule uses a media condition (size, bitrate, height, codec) and that value is unknown, the rule does not match.

## When several rules match

The winner is chosen in three steps.

1. **Priority.** Each rule has a priority number (default 0). Matching rules with the highest priority win outright, whatever their position or strategy. Use this for exemptions, e.g. an "Admins" rule with priority 100.
2. **Strategy** (*When several rules match*). Among the rules at that highest priority:

   | Strategy | Winner |
   |---|---|
   | **Most specific** (default) | The rule that targets playback most narrowly (see below). |
   | **Most restrictive** | The strictest action (deny overrides). |
   | **Most permissive** | The most lenient action (allow overrides). |
   | **First match** | The first rule in the list (classic firewall behaviour). |

3. **List order.** Breaks any tie that remains, so ordering always matters.

### Specificity

Specificity is compared category by category, like CSS selector specificity, and is shown on each rule as `who·where·what`:

| Category | What counts |
|---|---|
| **who** | Users (2), client names (1). |
| **where** | IP ranges (2, or 1 when inverted), network (1). |
| **what** | 1 per media condition: media type, libraries, codecs, size, bitrate, height. |

A rule that names users or clients therefore always beats a rule that only names locations, and that in turn beats a rule about media. Within the same category, more conditions win. A broad rule higher in the list no longer hides a narrower one.

### Bitrate caps

With *Combine bitrate caps* on (the default), the lowest cap among all matching rules at the winning priority applies, not only the winner's cap. For example, a "VPN → 8 Mbps" rule keeps its cap even when a more specific rule decides the action. Caps from lower-priority rules are ignored, so a priority exemption also lifts caps.

### Seeing why

Every log line includes the explanation, e.g.:

> 'Remote 4K HEVC' wins: it is the most specific (0·1·3).

The *Test the saved rules* section lists every rule with one of these results:
- the winner (trophy icon),
- matched but outranked,
- did not match, with the first condition that failed (e.g. `client IP 203.0.113.7 is not in the listed ranges`).

## Actions

| Action | Direct play | Remux / direct stream | Audio transcode | Video transcode |
|---|:-:|:-:|:-:|:-:|
| Allow everything | ✔ | ✔ | ✔ | ✔ |
| Block video transcoding | ✔ | ✔ | ✔ | ✖ |
| Block all transcoding | ✔ | ✔ | ✖ | ✖ |
| Direct play only | ✔ | ✖ | ✖ | ✖ |

A rule can also **cap the streaming bitrate**. Global settings add a **server-wide limit on concurrent video transcodes**.

Burning in subtitles counts as video transcoding.

## How it works

1. **PlaybackInfo filter.** An MVC action filter wraps `/Items/{id}/PlaybackInfo` and `/LiveStreams/Open`.
   - Before the action, it applies bitrate caps.
   - After the action, Jellyfin has already decided how each media source would be delivered. The plugin classifies that decision from the source's `TranscodeReasons` and transcoding URL, then removes any delivery the policy forbids.
   - If nothing playable is left, the response carries the `NotAllowed` error code, so clients show a clear message.
2. **Active session enforcer** (optional, on by default). Some clients build stream URLs themselves instead of asking PlaybackInfo first. This background service watches playback start and progress events. When a session transcodes against the policy, it kills the transcode job, stops playback on the client and, optionally, shows the client a message.

Blocked decisions are always logged. Turn on *Log every decision* to also log allowed ones.

## Decision history

The **History** tab on the configuration page shows what the policy decided. It records exactly what the plugin logs:

- **Always:** blocked playback, and sessions stopped by the enforcer.
- **Optionally:** allowed transcodes, including capped ones. Turn on *Log and record every decision* to include them.

Plain direct play never needs a policy decision, so it is never logged or recorded.

### What the tab shows

- **Summary tiles** for blocked, stopped and allowed transcodes, plus the busiest rule. Click a tile to filter the table.
- **Filters:** period (24 h, 7 days, 30 days or all), outcome, user, and free-text search over item, client, device, IP and rule.
- **Row details:** click a row to see the media details, the reason, and why the rule won.
- **Test with these values:** a button in each row's details that re-runs that playback through the rule tester, which is handy after changing rules.
- **CSV export** and **Clear history**.

### Repeated decisions

Clients request playback info several times per playback: on start, seek, or a track or quality switch. Identical decisions within 2 minutes of each other are therefore collapsed into one row with a counter (×4).

### Storage and retention

- **Location:** a SQLite database at `<Jellyfin data>/transcodecontrol/history.db`, accessed through EF Core, the same data stack Jellyfin uses for its own database. The plugin ships no database libraries of its own and binds to the server's copies. The file sits outside the plugin folder, so it survives upgrades.
- **No playback delay:** decisions are written in the background, so playback never waits for the disk.
- **Retention:** 30 days and at most 50,000 rows by default. The daily scheduled task *Prune transcode decision history* applies it; you can find it under *Dashboard → Scheduled Tasks → Transcode Control*.

### Privacy

- **IPs are masked before storage:** IPv4 keeps the first three parts (`203.0.113.x`); IPv6 keeps only the network half (the `/64` prefix). Local versus remote is still recorded.
- **Access:** only administrators can read the history (`/TranscodeControl/History*`).
- **Turning it off:** clear *Keep decision history* to stop recording without changing logging.

## Testing rules

The configuration page has a **Test the saved rules** section. Enter a client IP, user, client name and item id (taken from the item page URL). It shows which rule matches each version of the item and the most expensive delivery that would be allowed. Nothing is played.

The same check is available as an admin-only API: `POST /TranscodeControl/Simulate`.

## Example setups

- **Never transcode 4K remotely:** Network = Remote, Video height ≥ 2160, action *Block video transcoding*.
- **Protect a weak NAS:** Default action *Block video transcoding*, then a first rule "Local clients allowed" (Network = Local, *Allow everything*).
- **Huge remuxes stay on the LAN:** Network = Remote, File size ≥ 30000 MB, action *Direct play only*.
- **VPN users get a bitrate cap:** IP ranges = `10.8.0.0/24`, action *Allow everything*, cap 8 Mbps.

## Installing

Requires Jellyfin **12.4** or later (`targetAbi 12.4.0.0`, .NET 10).

### From the plugin repository (recommended)

1. In Jellyfin, open *Dashboard → Plugins → Repositories* (the *Manage repositories* button on the Catalog tab in newer dashboards).
2. Add a repository with any name and this URL:

   ```
   https://raw.githubusercontent.com/zafayar/jellyfin-plugin-transcode-control/master/manifest.json
   ```

3. Open the *Catalog*, find **Transcode Control** under *General*, and install it.
4. Restart Jellyfin.

New releases then show up as updates in the dashboard like any official plugin.

### Manual install

1. Download `transcode-control_<version>.zip` from the [releases](https://github.com/zafayar/jellyfin-plugin-transcode-control/releases).
2. Extract it into a folder named `Transcode Control_<version>` inside your Jellyfin plugins directory.
3. Restart Jellyfin.

### Build script

`build.ps1` runs on PowerShell 7+ on any OS, and on Windows PowerShell 5.1. It reads the name, GUID, version, `targetAbi` and artifacts from `build.yaml`, then:

1. runs the tests,
2. publishes the plugin with that version stamped into the DLL,
3. creates `dist/Transcode Control_<version>/` containing the DLL and a generated `meta.json` (Jellyfin's local plugin manifest).

```powershell
./build.ps1                                   # build into ./dist
./build.ps1 -Zip                              # also create an installable zip, and print its MD5
./build.ps1 -PluginsDir "C:\ProgramData\Jellyfin\Server\plugins"   # build and install
```

`-PluginsDir` removes older `Transcode Control_*` folders first, so Jellyfin never loads two versions.

Other options:

| Option | Effect |
|---|---|
| `-Version 1.0.1.0` | Overrides the version in `build.yaml`. |
| `-SkipTests` | Skips the test run. |
| `-Configuration Debug` | Builds in Debug mode. |

Typical plugin directories:

| Platform | Path |
|---|---|
| Windows | `C:\ProgramData\Jellyfin\Server\plugins` |
| Linux | `/var/lib/jellyfin/plugins` |
| Docker | `/config/plugins` |

Restart Jellyfin after installing, then configure the plugin under *Dashboard → Plugins → Transcode Control*.

### Publishing a release

1. Bump `version` in `build.yaml`, and add a `<version>: …` line at the top of its `changelog`.
2. Create a GitHub release tagged `v<version>`, e.g. `v1.2.1.0`.
3. `.github/workflows/release.yaml` then:
   - runs the tests,
   - builds `transcode-control_<version>.zip` with `build.ps1` and attaches it to the release,
   - adds the version (with its MD5 checksum) to `manifest.json` on `master` using `scripts/update-manifest.ps1`.

   That last step is what makes Jellyfin offer the update.

## Development

```sh
dotnet build
dotnet test --solution Jellyfin.Plugin.TranscodeControl.slnx
```

The project follows the official [jellyfin-plugin-template](https://github.com/jellyfin/jellyfin-plugin-template):

- `BasePlugin<T>` + `IHasWebPages`, with an embedded configuration page.
- `IPluginServiceRegistrator` for dependency injection.
- `ExcludeAssets=runtime` on the Jellyfin packages.
- Warnings treated as errors, with StyleCop, Serilog and multithreading analyzers.
- The shared `jellyfin-meta-plugins` CI workflows.

The rule engine (`Policy/`) has no Jellyfin server dependencies and is covered by unit tests.

### Artwork

The source artwork is `assets/icon.svg` and `assets/thumb.svg`.

| Command | Effect |
|---|---|
| `./assets/render.ps1` | Regenerates the PNGs with headless Edge or Chrome. |
| `./build.ps1` | Ships `thumb.png` (1280×720, the dashboard card image) next to the DLL and references it from `meta.json` → `imagePath`. |

The configuration page also adds a *Transcode Control* entry (Material icon `tune`) to the dashboard sidebar.

## License

GPL-3.0, like Jellyfin itself.
