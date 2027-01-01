using System.Diagnostics;
using System.Text.RegularExpressions;
using MedicBot.Harness;

// Usage: dotnet run --project tests/MedicBot.Harness [-- [--filter text] [--keep-db] [--no-build] [--log] [--serve]]
Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args is [FakeListener.Argument, var harnessUrl])
{
    return await FakeListener.RunAsync(new Uri(harnessUrl));
}

string? filter = null;
bool keepDatabase = false, build = true, showLog = false, serve = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--filter" when i + 1 < args.Length: filter = args[++i]; break;
        case "--keep-db": keepDatabase = true; break;
        case "--no-build": build = false; break;
        case "--log": showLog = true; break;
        case "--serve": serve = true; break;
        default:
            Console.Error.WriteLine($"Unknown option: {args[i]}\nOptions: --filter <text>, --keep-db, --no-build, --log, --serve");
            return 2;
    }
}

var total = Stopwatch.StartNew();
var root = FindRepositoryRoot();
var botProject = Path.Combine(root, "MedicBot", "MedicBot.csproj");
var botDll = Path.Combine(root, "MedicBot", "bin", "Debug", "MedicBot.dll");
var hooksDll = Path.Combine(root, "tests", "MedicBot.Harness.Hooks", "bin", "Debug", "net10.0", "MedicBot.Harness.Hooks.dll");
var sandbox = Path.Combine(Path.GetTempPath(), "medicbot-harness", $"{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}");
Directory.CreateDirectory(sandbox);

// The build and the database start do not depend on each other.
var databaseTask = TestDatabase.StartAsync(keepDatabase);
if (build && !await BuildAsync(botProject))
{
    try { await (await databaseTask).DisposeAsync(); } catch (Exception e) { Console.Error.WriteLine(e.Message); }
    return 1;
}

await using var database = await databaseTask;
await using var world = await World.CreateAsync(database, botDll, hooksDll, sandbox);
Console.WriteLine($"Ready after {total.Elapsed.TotalSeconds:0.0} s\n");

if (serve)
{
    await world.ResetAsync();
    await world.Discord.MoveAsync(world.Alice, world.Home, World.Voice);
    await world.SetPointsAsync(world.Alice, 500);
    var cookies = new[] { world.Alice, world.Bob, world.BotOwner }.ToDictionary(u => u.Name,
        u => $"{LoginCookie.Name}={LoginCookie.Create(world.Bot, u, DateTimeOffset.UtcNow, TimeSpan.FromDays(1))}");
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { url = world.Bot.Url, cookies }));
    await Console.In.ReadToEndAsync();
    await File.WriteAllTextAsync(Path.Combine(sandbox, "bot.log"), world.FullLog);
    Console.WriteLine($"Bot log: {Path.Combine(sandbox, "bot.log")}");
    return 0;
}

var failures = new List<string>();
var passed = 0;
foreach (var (name, run) in Scenarios.All)
{
    if (filter is not null && !filter.Split(',').Any(f => name.Contains(f.Trim(), StringComparison.OrdinalIgnoreCase)))
    {
        continue;
    }

    var watch = Stopwatch.StartNew();
    try
    {
        await world.ResetAsync();
        await run(world);
        passed++;
        Console.WriteLine($"  PASS  {name} ({watch.ElapsedMilliseconds} ms)");
    }
    catch (Exception e)
    {
        failures.Add(name);
        Console.WriteLine($"  FAIL  {name} ({watch.ElapsedMilliseconds} ms)");
        Console.WriteLine("        " + (e is CheckFailedException ? e.Message : e.ToString()).ReplaceLineEndings("\n        "));
        foreach (var line in world.InterestingLogLines())
        {
            Console.WriteLine($"        bot> {line}");
        }
    }
}

// A gap in the fakes could hide a real bug, so it counts as a failure.
foreach (var call in world.Discord.UnknownCalls.Concat(world.Lavalink.UnknownCalls).Distinct())
{
    failures.Add($"The fakes do not support: {call}");
    Console.WriteLine($"  FAIL  The fakes do not support: {call}");
}

var logFile = Path.Combine(sandbox, "bot.log");
await File.WriteAllTextAsync(logFile, world.FullLog);
if (showLog)
{
    Console.WriteLine(world.FullLog);
}

Console.WriteLine($"\n{passed} passed, {failures.Count} failed in {total.Elapsed.TotalSeconds:0.0} s. Bot log: {logFile}");
return failures.Count == 0 && passed > 0 ? 0 : 1;

static string FindRepositoryRoot()
{
    for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
    {
        if (File.Exists(Path.Combine(folder.FullName, "MedicBot.sln")))
        {
            return folder.FullName;
        }
    }

    throw new InvalidOperationException("MedicBot.sln was not found above the harness.");
}

static async Task<bool> BuildAsync(string project)
{
    using var process = Process.Start(new ProcessStartInfo("dotnet", ["build", project, "-c", "Debug", "-v", "q", "--nologo"])
        { RedirectStandardOutput = true })!;
    var output = await process.StandardOutput.ReadToEndAsync();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0)
    {
        Console.WriteLine("The bot does not build:");
        foreach (var line in Regex.Matches(output, @".*: error .*").Select(m => m.Value.Trim()).Distinct())
        {
            Console.WriteLine("  " + line);
        }
    }

    return process.ExitCode == 0;
}
