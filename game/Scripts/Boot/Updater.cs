using System;
using System.IO;
using System.Linq;

namespace I76.Game.Boot;

/// <summary>
/// The one-click update's logic, with no engine calls so it can be tested (<see cref="UpdateInstall"/> runs it).
/// The build updates the folder it runs from: it fetches its platform's zip of the latest release, unpacks it beside the game
/// (.i26-update/ in that folder), and after the game quits a small script swaps in what the zip ships (the executable, the pck, the
/// data folder or I26.app, the readme and notices), each top-level entry whole, keeping the replaced ones in .i26-update/old/ and putting
/// them back if a move fails. Everything else in the folder (i76/, nitro/, the original game's own files) is left alone; settings and saves
/// live in the user folder, not here.
/// </summary>
public static class Updater
{
    public const string WorkFolder = ".i26-update";

    /// <summary>The release zip's suffix for this platform ("windows", "linux", "linux-arm64", "macos"), or null where no zip is made.</summary>
    public static string? Platform(string osName, System.Runtime.InteropServices.Architecture arch) => osName switch
    {
        "Windows" when arch == System.Runtime.InteropServices.Architecture.X64 => "windows",
        "Linux" or "FreeBSD" when arch == System.Runtime.InteropServices.Architecture.X64 => "linux",
        "Linux" when arch == System.Runtime.InteropServices.Architecture.Arm64 => "linux-arm64",
        "macOS" => "macos",
        _ => null,
    };

    /// <summary>The game zip for the platform: i26-TAG-PLATFORM.zip (TAG without its "v"), never the dedicated server's i26-server-... zip.</summary>
    public static UpdateCheck.Asset? PickAsset(UpdateCheck.Release r, string platform)
    {
        string want = $"i26-{r.Tag.TrimStart('v', 'V')}-{platform}.zip";
        return r.Assets.FirstOrDefault(a => string.Equals(a.Name, want, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Where the running release is installed and how it starts again: the folder the zip's i26-VERSION/ was unpacked as, and the path
    /// of the executable (Windows, Linux) or I26.app (macOS) in it, relative to that folder. Null for anything else: an editor or source
    /// run, a translocated macOS app (run from a quarantined download without moving it: a read-only copy), an executable not where a
    /// release puts it.
    /// </summary>
    public static (string Dir, string Launch)? Install(string executable, string platform)
    {
        if (string.IsNullOrEmpty(executable) || executable.Contains("/AppTranslocation/", StringComparison.Ordinal)) return null;
        string full = Path.GetFullPath(executable);
        if (platform == "macos")
        {
            // .../FOLDER/I26.app/Contents/MacOS/I26
            var macos = Path.GetDirectoryName(full);
            var contents = macos is null ? null : Path.GetDirectoryName(macos);
            var app = contents is null ? null : Path.GetDirectoryName(contents);
            if (app is null || Path.GetFileName(macos) != "MacOS" || Path.GetFileName(contents) != "Contents" || !app.EndsWith(".app", StringComparison.Ordinal)) return null;
            var dir = Path.GetDirectoryName(app);
            return dir is null ? null : (dir, Path.GetFileName(app));
        }
        string name = Path.GetFileName(full);
        string expected = platform switch { "windows" => "i26.exe", "linux" => "i26.x86_64", "linux-arm64" => "i26.arm64", _ => "" };
        if (!string.Equals(name, expected, StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetDirectoryName(full) is { } d ? (d, name) : null;
    }

    /// <summary>The one folder an unpacked zip holds (its i26-VERSION/), or null when it holds anything else.</summary>
    public static string? ZipRoot(string unpacked)
    {
        var entries = Directory.GetFileSystemEntries(unpacked).Where(e => Path.GetFileName(e) != "__MACOSX").ToArray();
        return entries.Length == 1 && Directory.Exists(entries[0]) ? entries[0] : null;
    }

    /// <summary>
    /// The swap, for sh (macOS, Linux): wait for the game (PID) to quit, move each top-level entry of NEW over the folder's (the old one to
    /// OLD), undo every move on a failure, start the game again and leave a log. Arguments: PID DIR NEW OLD LAUNCH LOG.
    /// </summary>
    public const string SwapSh = """
        #!/bin/sh
        # I26's updater: swaps a downloaded release into the game's folder once the game has quit (written and started by the game).
        pid="$1"; dir="$2"; new="$3"; old="$4"; launch="$5"; log="$6"
        exec >>"$log" 2>&1
        echo "update: waiting for the game ($pid) to quit"
        i=0; while kill -0 "$pid" 2>/dev/null; do sleep 0.2; i=$((i+1)); [ $i -gt 600 ] && { echo "update: the game did not quit"; exit 1; }; done
        rm -rf "$old" && mkdir -p "$old" || exit 1
        moved="$old.moved"; : > "$moved"
        undo() {
          echo "update: failed; putting the old files back"
          while IFS= read -r e; do
            rm -rf "$dir/$e"
            if [ -e "$old/$e" ] || [ -L "$old/$e" ]; then mv "$old/$e" "$dir/$e"; fi
          done < "$moved"
          start; exit 1
        }
        start() {
          case "$launch" in
            *.app) open -n "$dir/$launch" ;;
            *) (cd "$dir" && nohup "./$launch" >/dev/null 2>&1 &) ;;
          esac
        }
        for p in "$new"/* "$new"/.[!.]*; do
          [ -e "$p" ] || [ -L "$p" ] || continue
          e=$(basename "$p")
          if [ -e "$dir/$e" ] || [ -L "$dir/$e" ]; then mv "$dir/$e" "$old/$e" || undo; fi
          printf '%s\n' "$e" >> "$moved"
          mv "$p" "$dir/$e" || undo
          echo "update: replaced $e"
        done
        echo "update: done"
        start
        """;

    /// <summary>The same swap for PowerShell (Windows), with retries while Windows still holds the game's files. Arguments: -GamePid -Dir -New -Old -Launch -Log.</summary>
    public const string SwapPs1 = """
        # I26's updater: swaps a downloaded release into the game's folder once the game has quit (written and started by the game).
        param([int]$GamePid, [string]$Dir, [string]$New, [string]$Old, [string]$Launch, [string]$Log)
        $ErrorActionPreference = 'Stop'
        function Say($t) { Add-Content -LiteralPath $Log -Value $t }
        Say "update: waiting for the game ($GamePid) to quit"
        try { Wait-Process -Id $GamePid -Timeout 120 } catch { }
        Start-Sleep -Milliseconds 500
        if (Test-Path -LiteralPath $Old) { Remove-Item -LiteralPath $Old -Recurse -Force }
        New-Item -ItemType Directory -Path $Old | Out-Null
        $done = New-Object System.Collections.Generic.List[string]
        function Retry([scriptblock]$b) { for ($i = 0; ; $i++) { try { & $b; return } catch { if ($i -ge 20) { throw }; Start-Sleep -Milliseconds 500 } } }
        try {
            foreach ($e in @(Get-ChildItem -LiteralPath $New -Force)) {
                $target = Join-Path $Dir $e.Name
                if (Test-Path -LiteralPath $target) { Retry { Move-Item -LiteralPath $target -Destination (Join-Path $Old $e.Name) } }
                $done.Add($e.Name)
                Retry { Move-Item -LiteralPath $e.FullName -Destination $target }
                Say "update: replaced $($e.Name)"
            }
            Say "update: done"
        } catch {
            Say "update: failed ($_); putting the old files back"
            foreach ($n in $done) {
                $t = Join-Path $Dir $n; $o = Join-Path $Old $n
                if (Test-Path -LiteralPath $t) { Remove-Item -LiteralPath $t -Recurse -Force }
                if (Test-Path -LiteralPath $o) { Move-Item -LiteralPath $o -Destination $t }
            }
        }
        Start-Process -FilePath (Join-Path $Dir $Launch) -WorkingDirectory $Dir
        """;
}
