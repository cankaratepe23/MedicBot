# MedicBot test harness

Starts the real bot and uses it the way people do: simulated users join voice channels, type commands, upload files and
call the web API. Everything runs on your own PC. It never touches the real Discord, Lavalink or production database.

```bash
dotnet run --project tests/MedicBot.Harness
```

It builds the bot, runs every scenario and ends with exit code 0 only if all of them pass. A run takes about a minute.

Needs the .NET 10 SDK, FFmpeg (`ffmpeg` and `ffprobe`) and Docker, and this image once (about 650 MB):

```bash
docker pull mongodb/mongodb-atlas-local:8.0.28
```

| Option | Effect |
|---|---|
| `--filter <text>` | Runs only the scenarios with this text in their name, for example `--filter images`. Separate several with commas. Runs with different filters can go at the same time |
| `--keep-db` | Leaves the database container running, so the next run starts faster |
| `--no-build` | Uses the bot as it was last built |
| `--log` | Prints the bot's whole log at the end |
| `--serve` | Runs no scenarios. Prints the bot's address and login cookies of the made-up people, and keeps running until the input ends. To try the web page with the real bot |

## How it works

| Part | Real or fake |
|---|---|
| Bot | The real build, unmodified, as its own process in an empty temporary folder with made-up secrets |
| MongoDB and search | Real, in a local container. Each run uses a new database and deletes it afterwards |
| Discord REST API, gateway and CDN | `FakeDiscord.cs` |
| Lavalink | `FakeLavalink.cs`. It records which file the bot started, with which filters, and whether the voice connection was up by then |
| Dictionaries and prayer times | `FakeWebServices.cs` |
| Clock | Real, but a scenario can set it with `World.SetClock`, for features that use `TimeProvider` |

`MedicBot.Harness.Hooks` is loaded into the bot process through `DOTNET_STARTUP_HOOKS`. It sends Discord and Lavalink
traffic to the fakes, blocks every other outgoing web request, and stops the bot if its database is not on this PC.

If the bot calls something the fakes do not support, the run fails and names the call, so gaps cannot hide a bug.

The harness projects are deliberately not in `MedicBot.sln`, so they cannot affect how the bot is built on the server.

## Adding a scenario

Add an entry to `Scenarios.cs`, or to `WebScenarios.cs` for the web UI. Points, prices, mutes and voice channels are reset before each one.

```csharp
("play: by name", async w =>
{
    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
    await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
}),
```

## What it does not cover

- Real audio: nobody listens to the sound, and there is no real voice connection or DAVE encryption.
- Differences between the real services and the fakes, for example rate limits and permissions.
- The production search index. The harness creates its own, based on what the bot's queries need.
- The web UI itself. Only the API that it uses is covered, and not logging in through Discord or CORS.

## Live test

`tests/live` checks the deployed bot on real Discord and in the web UI, including how the sound arrives. See its [README](live/README.md).
