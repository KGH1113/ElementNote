using System;
using System.IO;
using ElementNoteMod.Platform;

namespace ElementNoteMod.App;

/// <summary>
/// The mod ships <c>ElementNote/macos/ElementNote.app.zip</c>, made by <c>ditto</c>,
/// and installs it to <c>~/Applications</c>, which Launchpad and Spotlight list.
/// </summary>
internal sealed class MacElementNoteApp : BundledElementNoteApp
{
  private const string AppName = "ElementNote.app";

  /// <summary>Holds the install stamp; ElementNote's own data stays in its app folder.</summary>
  internal const string StateFolderName = "io.github.kgh1113.elementnotemod";

  // CFBundleExecutable; the keyboard helper it starts shares the name.
  private const string ExecutableName = "element-note";
  private static readonly TimeSpan QuickTimeout = TimeSpan.FromSeconds(10);
  private static readonly TimeSpan UnpackTimeout = TimeSpan.FromSeconds(60);

  public MacElementNoteApp(string versionFolder)
    : this(versionFolder, Environment.GetEnvironmentVariable("HOME") ?? "") { }

  // The app stays where Element installed it, so players who move over keep
  // its Launchpad entry and the permissions macOS granted it. Element 1.0.0
  // kept a copy in its own support folder; that one goes once this is installed.
  private MacElementNoteApp(string versionFolder, string home)
    : base(
      Path.Combine(versionFolder, "ElementNote", "macos", AppName + ".zip"),
      Path.Combine(home, "Applications", AppName),
      Path.Combine(home, "Library", "Application Support", StateFolderName),
      Path.Combine(home, "Library", "Application Support", "io.github.kgh1113.element", AppName)
    ) { }

  public override bool IsRunning() => SystemCommand.Run("/usr/bin/pgrep", "-x " + ExecutableName, QuickTimeout) == 0;

  // -g keeps the game in front. LaunchServices reuses a running instance.
  public override void Launch() =>
    SystemCommand.RunOrThrow(
      "/usr/bin/open",
      "-g -a " + SystemCommand.Quote(InstalledPath) + " --args " + LaunchedByGameArgument,
      QuickTimeout
    );

  // ditto keeps the executable bit and code signature a plain unzip drops.
  // The archive is part of this mod, which already runs native code in the
  // game, so its copy does not inherit the downloaded zip's quarantine.
  protected override void Unpack(string source, string staging) =>
    SystemCommand.RunOrThrow(
      "/usr/bin/ditto",
      "-x -k --noqtn " + SystemCommand.Quote(source) + " " + SystemCommand.Quote(staging),
      UnpackTimeout
    );
}
