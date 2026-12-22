# VPE Player Privacy Policy

This policy covers the crash reports, problem reports, and performance data that VPE Player and VPE Player Lite send to the Visual Pinball Engine project. The VPE team uses this information to diagnose crashes and bugs, respond to reports, and improve performance across different hardware and graphics settings.

## Automatic crash and error reports

In builds configured for crash reporting, automatic reporting is on by default. The player sends crashes, selected errors, and basic session information to Sentry so we can see which releases are affected. A report can include error messages, stack traces, recent log entries, a session reference, and technical details such as the player build, operating system, hardware, graphics driver, display and input devices, settings, plug-ins, and the table being loaded or played. A native crash can produce a crash dump that contains portions of the player's memory. The player masks known home-directory paths and usernames in supported diagnostic text. Some diagnostic information, including logs and crash dumps, can still contain personal details.

To turn off automatic reporting, quit the player, set `"errorReporting": "off"` in its `player-config.json`, and reopen it. On Windows, that file is in `%LOCALAPPDATA%\VPE Player` or `%LOCALAPPDATA%\VPE Player Lite`. You can still send a problem report yourself. The player may send queued reports after a restart or when a connection becomes available.

## Reports you send yourself

When you select **Send Report**, the player saves a copy on your device and sends the report to Sentry when the build has reporting configured. The report includes your title and description, any contact details you enter, recent logs, diagnostics, and a copy of your player settings with known home paths masked. If **Attach a screenshot** is selected, the report also includes the captured game image. You can clear that option before sending. The player remembers the contact field on your device so you can reuse it. We use the contact details you provide to follow up on your report. [Sentry Privacy Policy](https://sentry.io/privacy/)

## Benchmarks and profiling

When you run a benchmark, the player saves the results on your device. **Send Results** is on by default. In builds configured for uploads, it sends the report and rendered playfield screenshots to the VPE benchmark service, which is hosted on Cloudflare. The report includes a randomly generated run ID, the time of the run, the player and table versions, hardware and display details, graphics settings, load times, and measurements such as frame rates, frame times, and CPU and GPU timings. We use this data to compare settings and hardware and to spot performance regressions.

The public benchmark dashboard can show individual results, hardware details, table names, and screenshots alongside aggregate statistics. Runs marked private are still uploaded and are available to dashboard administrators while they are marked private. To keep a benchmark on your device, set **Settings → Benchmark → Send Results** to **Off** before running it. Turning it off also pauses pending uploads. Incomplete uploads can resume if you turn sharing back on while they are still pending. [VPE Benchmark Dashboard](https://benchmarks.vpengine.org)

The benchmark service uses your IP address to limit uploads and stores a short-lived, salted identifier for that purpose. The benchmark report itself has no IP address field. Cloudflare processes network requests to deliver and protect the service. [Cloudflare Privacy Policy](https://www.cloudflare.com/privacypolicy/)

If you deliberately start the player with `--vpe-profile` and automatic reporting is enabled, the player can also send startup, loading, and gameplay timings, performance counters, and diagnostic traces to Sentry. This is separate from the **Send Results** setting for benchmarks.

## Retention and privacy requests

Sentry retains error events and attachments for 30 or 90 days depending on the plan. Retention for profiling data varies by data type. Benchmark reports and screenshots can remain on the dashboard for long-term performance comparisons until removed. Turning off uploads affects future transfers. To ask us to remove information already sent, contact the VPE team. [Sentry retention information](https://www.sentry.help/en/articles/13964336-why-does-the-event-count-in-my-issue-not-match-up-with-the-count-in-the-all-events-tab-of-the-issue)

For privacy questions or to request access, correction, or deletion, email the project maintainer at [freezy@vpdb.io](mailto:freezy@vpdb.io). If you have a report reference or benchmark run URL, include it so we can locate the record. Copies of public benchmark results that other people have saved may remain available outside the VPE service.
