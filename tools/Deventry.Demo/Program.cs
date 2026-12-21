// deventry-demo: demo content for trying Deventry's UI and for its screenshots, with no account and no tokens.
//
//   deventry-demo <folder> [--theme system|light|dark] [--style standard|claude|codex] [--projects <folder>] [--still] [--quiet]
//
// Makes, in <folder> (replacing what an earlier run made there):
//   home/           for DEVENTRY_HOME: settings with fake-claude as Claude Code and the theme and style asked for
//                   (--still reduces motion, so Joulene on the composer stands still for screenshots, and --quiet
//                   turns the OS's notifications off, which a Deventry kept behind other windows would send),
//                   seven tabs over three game projects (Unreal in C++, Unity in C#, Godot): the first with a long
//                   conversation and changed files, one with every file reviewed, one with images, a video and a
//                   sound for its Media window, and a thread with two sub-threads, a plan, a task list part-way done
//                   and three subagents; an API-key account, Studio, which
//                   orbit-game's group and one starfall tab run on; the older projects as recent folders; and a usage
//                   history that ends now, with the plan's usage and a month of Studio's spend
//   claude-config/  for CLAUDE_CONFIG_DIR: the tabs' transcripts, with the subagents' beside them, and past sessions
//                   for History: more in each project, one in a worktree of starfall, and four older projects
//   codex-home/     for CODEX_HOME: the Codex tab's conversation in tidepool, which fake-codex reads back, and its
//                   session file for History; fake-codex, as Codex, reports its usage (FAKE_CODEX_USAGE=demo)
//   copilot-home/   for COPILOT_HOME: two past GitHub Copilot sessions for History, in tidepool and orbit-game. The
//                   demo has no stand-in for Copilot, so its path names a file that isn't there
//   usage.json      for FAKE_CLAUDE_USAGE: the plan usage fake-claude reports, where the history ends
//   projects/       three git repositories, with Claude's changes in their working trees, the older projects' empty
//                   folders, and fake-codex in .codex, as the demo's Codex. --projects puts them elsewhere: the
//                   conversation shows their paths, so a short one such as C:\Demo reads better.
// then prints the environment to run Deventry with. A folder it would replace must be empty or one it made.
//
//   deventry-demo --stand-in-editor <uproject>
//
// stands in for the Unreal editor with <uproject> open, run as a copy named UnrealEditor: it writes the project's
// Saved/Logs/<Name>.log and waits, for the guide's picture of an editor's log (StandInEditor.cs).
//
// tools/Deventry.Demo/screenshots.ps1 takes the README's screenshots with it, on Windows.
using Deventry.Agents.Codex;
using Deventry.Core.Agents;
using Deventry.Core.Demo;
using Deventry.Core.Development;
using Deventry.Core.Settings;
using Deventry.Demo;
using Deventry.Usage.Demo;

if (args is ["--stand-in-editor", var standInProject])
{
    return StandInEditor.Run(standInProject);
}

const string Usage = "usage: deventry-demo <folder> [--theme system|light|dark] [--style standard|claude|codex] [--projects <folder>] [--still] [--quiet]";
string? folder = null;
string? projects = null;
var still = false;
var quiet = false;
var theme = ThemeChoice.Dark;
var style = AppStyle.Standard;
try
{
    var rest = new Queue<string>(args);
    while (rest.TryDequeue(out var arg))
    {
        switch (arg)
        {
            case "--theme":
                theme = Enum.Parse<ThemeChoice>(Next(rest), ignoreCase: true);
                break;
            case "--style":
                style = Enum.Parse<AppStyle>(Next(rest), ignoreCase: true);
                break;
            case "--projects":
                projects = Next(rest);
                break;
            case "--still":
                still = true;
                break;
            case "--quiet":
                quiet = true;
                break;
            default:
                folder = folder is null && !arg.StartsWith('-') ? arg : throw new ArgumentException($"Unexpected argument: {arg}");
                break;
        }
    }
    if (folder is null)
    {
        throw new ArgumentException("Which folder?");
    }
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(Usage);
    return 2;
}

folder = Path.GetFullPath(folder);
projects = Path.GetFullPath(projects ?? Path.Combine(folder, "projects"));
try
{
    // Projects inside the folder go with it.
    DemoFolder.Replace(folder);
    DemoFolder.Replace(projects);
}
catch (IOException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

// The usage history ends now, so the header's projection reads best soon after.
var now = DateTimeOffset.Now;
// The demo's Codex, copied in beside the projects: Settings shows where it is, which a picture of it then says nothing
// about this checkout.
var codex = Path.Combine(projects, ".codex");
Directory.CreateDirectory(codex);
foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "fake-codex.*"))
{
    File.Copy(file, Path.Combine(codex, Path.GetFileName(file)), overwrite: true);
}
var usage = Path.Combine(folder, "usage.json");
var written = await DemoHome.WriteAsync(folder, projects, now, new DemoOptions
{
    ClaudePath = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "fake-claude.exe" : "fake-claude"),
    // No stand-in for GitHub Copilot, only its past sessions: the demo mustn't run the copilot of whoever takes the
    // screenshots, nor list their sessions.
    Agents = [new AgentDemoChoice(CodexDemo.Instance, Path.Combine(codex, OperatingSystem.IsWindows() ? "fake-codex.exe" : "fake-codex")),
        new AgentDemoChoice(Deventry.Agents.Copilot.CopilotDemo.Instance, null)],
    Theme = theme,
    Style = style,
    Still = still,
    Quiet = quiet,
    Window = new WindowPlacement(60, 40, 1480, 920, IsMaximized: false),
    WriteUsage = (paths, _, tabs) => DemoUsage.Write(paths.UsageDatabase, usage, now.ToUniversalTime(), tabs),
}, DemoRepositories.Make);
var home = Path.GetDirectoryName(written.Paths.DataDirectory)!;
var config = written.ClaudeConfig;

Console.WriteLine($"""
    Demo content in {folder}, with its projects in {projects}.
    Run Deventry with these set (the usage history ends now, so the header's projection reads best soon after):

      DEVENTRY_HOME={home}
      CLAUDE_CONFIG_DIR={config}
      FAKE_CLAUDE_USAGE={usage}
      CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
      CODEX_HOME={written.Homes[CodexAgent.KindName]}
      FAKE_CODEX_USAGE=demo
      COPILOT_HOME={written.Homes[Deventry.Agents.Copilot.CopilotAgent.KindName]}
    """);
return 0;

static string Next(Queue<string> rest) => rest.TryDequeue(out var value) ? value : throw new ArgumentException("A value is missing.");
