using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace FrightWorks;

// DataImport's questions and progress window (the launcher's): the copy itself is in DataImport.cs, which the game's
// helper shares for its setup step.
static partial class DataImport
{
    public static async Task OfferAtStart(DataPaths paths, string title, Window? owner = null)
    {
        if (paths.DevTree) return;
        var userData = paths.UserData;
        if (File.Exists(Path.Combine(userData, Mark)) || File.Exists(Path.Combine(userData, OldMark)) ||
            File.Exists(paths.ConfigPath) || HasFiles(paths.Saves))
            return;
        var source = FindNewest(paths);
        if (source == null) return;
        bool yes = await Dialogs.YesNo(owner,
            $"Found your saves and settings from an earlier version in\n{source.Name}\n\nCopy its saves, settings, controls " +
            "and mods into this one?" + (CopiesDisc(source, paths) ? " Its game files come too, so you don't have to choose the disc again." : "") +
            "\n\nThe old folder is left as it is. Extras > Folders can copy from another folder later.");
        Directory.CreateDirectory(userData);
        if (!yes)
        {
            File.WriteAllText(Path.Combine(userData, Mark), $"Not copied from {source.Name}{Environment.NewLine}");
            return;
        }
        var (error, _) = await Import(source, paths, title, owner);
        if (error != null)
            await Dialogs.Message(owner, $"Copying stopped: {error.Message}\n\nCopy the old folder's files by hand if something is missing.");
        File.WriteAllText(Path.Combine(userData, Mark),
                          $"{(error == null ? "Copied" : "Partly copied")} from {source.Name}{Environment.NewLine}");
    }

    // Extras > Folders: the player picks the old game's folder (or its data or UserData folder, or a Documents data folder).
    public static async Task FromFolder(Window owner, DataPaths paths, string title)
    {
        var folder = await ControllerDialogs.PickPath(owner,
            "Choose the folder of the earlier FrightWorks or Refrightened (the one with its launcher), or a folder with a Config.toml", folder: true);
        if (folder == null) return;
        var source = Describe(folder);
        if (source == null || SameFolder(source.UserData, paths.UserData))
        {
            await Dialogs.Message(owner, "No saves or settings of another copy of the game are in\n" + folder);
            return;
        }
        if (!await Dialogs.YesNo(owner, $"Copy the saves, settings, controls and mods from\n{source.Name}?" +
                                        (CopiesDisc(source, paths) ? " The game files come too." : "") +
                                        "\n\nFiles this game already has are kept; the old folder is left as it is."))
            return;
        var (error, skipped) = await Import(source, paths, title, owner);
        await Dialogs.Message(owner, error != null ? $"Copying stopped: {error.Message}"
                                     : skipped > 0 ? $"Done. {skipped} file(s) this game already had were kept as they are."
                                     : "Done.");
    }

    // Copies everything (the disc into a staging folder first) and points the settings at this game's disc.
    // Returns the error, if any, and how many files were already there.
    static async Task<(Exception? error, int skipped)> Import(Source source, DataPaths paths, string title, Window? owner)
    {
        bool configCopied = !File.Exists(paths.ConfigPath);
        var files = Files(source, paths);
        bool copyDisc = CopiesDisc(source, paths);
        var staging = paths.Disc + ".new";
        if (copyDisc)
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            foreach (var f in Directory.EnumerateFiles(source.Disc!, "*", SearchOption.AllDirectories))
                files.Add((f, Path.Combine(staging, Path.GetRelativePath(source.Disc!, f))));
        }
        var (error, skipped) = await Copy(files, title, owner);
        if (error == null && copyDisc)
        {
            try
            {
                if (Directory.Exists(paths.Disc)) Directory.Delete(paths.Disc, true);
                Directory.Move(staging, paths.Disc);
            }
            catch (Exception e) { error = e; }
        }
        if (copyDisc && error != null && Directory.Exists(staging))
        {
            try { Directory.Delete(staging, true); } catch (Exception) { }
        }
        bool discHere = File.Exists(Path.Combine(paths.Disc, "sys", "boot.bin"));
        if ((configCopied && File.Exists(paths.ConfigPath)) || (copyDisc && discHere))
        {
            var cfg = new GameConfig(paths.ConfigPath);
            if (discHere) cfg.Set("paths", "dvd_root", paths.DvdRootValue);
            else if (source.Disc != null) cfg.SetString("paths", "dvd_root", source.Disc);  // the old one, where it is
            if (configCopied) cfg.Remove("paths", "saves_dir");  // the saves were copied to this game's saves folder
            cfg.Save();
        }
        return (error, skipped);
    }

    // Copies with a small progress window; never overwrites a file the game already has.
    static async Task<(Exception? error, int skipped)> Copy(List<(string from, string to)> files, string title, Window? owner)
    {
        Exception? error = null;
        int skipped = 0;
        var dialog = Dialogs.Make(title, owner);
        dialog.WindowDecorations = WindowDecorations.BorderOnly;
        var label = Skin.Note("Copying...");
        label.Foreground = Skin.Brush(Skin.Cream);
        var bar = new ThemedBar { Maximum = Math.Max(1, files.Count), Width = 448 };
        dialog.Content = new Border
        {
            Padding = new Thickness(16, 14, 16, 14),
            Child = new StackPanel { Orientation = Orientation.Vertical, Children = { label, bar } },
        };
        bool done = false;
        dialog.Closing += (_, e) => e.Cancel = !done;  // it closes itself when the copy ends
        dialog.Opened += async (_, _) =>
        {
            var progress = new Progress<int>(i =>
            {
                bar.Value = Math.Min(i, bar.Maximum);
                label.Text = $"Copying: {i}/{files.Count} files";
            });
            try
            {
                await Task.Run(() =>
                {
                    for (int i = 0; i < files.Count; i++)
                    {
                        var (from, to) = files[i];
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        if (!File.Exists(to)) File.Copy(from, to);
                        else skipped++;
                        if (i % 20 == 0) ((IProgress<int>)progress).Report(i);
                    }
                });
            }
            catch (Exception e) { error = e; }
            done = true;
            Dispatcher.UIThread.Post(dialog.Close);
        };
        await Dialogs.ShowModal(dialog, owner);
        return (error, skipped);
    }
}
