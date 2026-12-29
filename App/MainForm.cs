using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using EmbedItems.Core;

namespace EmbedItems.App;

/// <summary>
/// The whole UI. Built in code (no designer file) so it stays readable and easy to change.
/// All work runs on a background task; Log() marshals messages back to the UI thread.
/// </summary>
sealed class MainForm : Form
{
    // shared
    readonly TextBox tmFolder = new() { Dock = DockStyle.Fill };
    readonly CheckBox overwriteFromDisk = new() { Text = "Update embedded items from my Items folder", Checked = true, AutoSize = true };
    readonly CheckBox reembedAll = new() { Text = "Re-embed everything", AutoSize = true };
    readonly CheckBox keepIcons = new() { Text = "Keep item icons", AutoSize = true };
    readonly CheckBox placeholders = new() { Text = "Use placeholders", AutoSize = true };
    readonly RadioButton saveAsNew =new() { Text = "Save as new file  (<name> (embedded).Map.Gbx)", Checked = true, AutoSize = true };
    readonly RadioButton replaceOriginal = new() { Text = "Replace the original map", AutoSize = true };
    readonly RichTextBox log = new()
    {
        ReadOnly = true, WordWrap = false, Dock = DockStyle.Fill, DetectUrls = false,
        BackColor = SystemColors.Window, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9.5f),
    };

    // Map tab
    readonly TextBox mapPath = new() { Dock = DockStyle.Fill };
    readonly TextBox mapName = new() { Dock = DockStyle.Fill, PlaceholderText = "unchanged" };
    readonly CheckBox embeddedSuffix = new() { Text = "Add \"(embedded)\"", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
    readonly ListView items = NewList(("Item (original path)", 360), ("State", 110), ("Placed", 55), ("What happens", 600));
    readonly CheckBox showAllFiles = new() { Text = "Show all files", AutoSize = true, Margin = new Padding(9, 7, 3, 3) };
    MapPlan? shownPlan;
    TrackmaniaFolder? shownTm;
    readonly CheckBox overwriteOnExtract = new() { Text = "Overwrite existing files when extracting", AutoSize = true };

    // Folder tab
    readonly TextBox scanFolder = new() { Dock = DockStyle.Fill };
    readonly CheckBox filterNotEmbedded = new() { Text = "Items not embedded yet", Checked = true, AutoSize = true };
    readonly CheckBox filterMissing = new() { Text = "Embedded items with missing files (saved in editor)", Checked = true, AutoSize = true };
    readonly CheckBox filterOutdated = new() { Text = "Embedded items older than my Items folder", Checked = true, AutoSize = true };
    readonly CheckBox folderSuffix = new() { Text = "Add \"(embedded)\" to the map names", Checked = true, AutoSize = true, Margin = new Padding(9, 7, 3, 3) };
    readonly ListView maps = NewList(("Map", 260), ("Status", 300), ("File", 600));

    // Watch tab
    readonly TextBox watchFolder = new() { Dock = DockStyle.Fill };
    readonly Button watchButton = new() { Text = "Start watching", AutoSize = true };
    readonly CheckBox watchSuffix = new() { Text = "Add \"(embedded)\" to the map names", Checked = true, AutoSize = true };
    MapWatcher? watcher;

    readonly List<Button> actionButtons = [];

    // updates (Help menu; the "available" entry sits at the right end of the menu bar and only shows when there is one)
    readonly AppSettings settings = AppSettings.Load();
    readonly ToolStripMenuItem checkForUpdates = new("Check for updates at start") { CheckOnClick = true };
    readonly ToolStripMenuItem showChanges = new("Show changes after updates") { CheckOnClick = true };
    readonly ToolStripMenuItem updateAvailable = new() { Alignment = ToolStripItemAlignment.Right, Visible = false, ForeColor = Color.ForestGreen };

    public MainForm(string? initialMap)
    {
        Text = "EmbedItems";
        Size = new Size(1240, 780);
        StartPosition = FormStartPosition.CenterScreen;
        maps.CheckBoxes = true;
        AddPathMenu(items, includeMap: true);
        AddPathMenu(maps, includeMap: false);

        var tm = TrackmaniaFolder.Find(initialMap);
        tmFolder.Text = tm?.Root ?? "";
        watchFolder.Text = tm?.MapsPath ?? "";
        scanFolder.Text = tm?.MapsPath ?? "";
        mapPath.Text = initialMap ?? "";

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(MapTab());
        tabs.TabPages.Add(FolderTab());
        tabs.TabPages.Add(WatchTab());

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 440 };
        split.Panel1.Controls.Add(tabs);
        var logPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        logPanel.Controls.Add(new Label { Text = "Messages", AutoSize = true, Margin = new Padding(3, 8, 3, 3), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        logPanel.Controls.Add(Button("Clear", () => { logQueue.Clear(); log.Clear(); }));
        logPanel.Controls.Add(log);
        logPanel.SetColumnSpan(log, 2);
        logPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        split.Panel2.Controls.Add(logPanel);
        // A new file is called "<name> (embedded)" in game by default; replacing the original keeps the name.
        // The checkbox (each tab has its own) can override that either way.
        saveAsNew.CheckedChanged += (_, _) => embeddedSuffix.Checked = folderSuffix.Checked = watchSuffix.Checked = saveAsNew.Checked;
        placeholders.CheckedChanged += (_, _) =>
        {
            saveAsNew.Text = $"Save as new file  (<name>{Suffix}.Map.Gbx)";
            embeddedSuffix.Text = $"Add \"{Suffix.Trim()}\"";
            folderSuffix.Text = watchSuffix.Text = $"Add \"{Suffix.Trim()}\" to the map names";
            mapName.Text = WithSuffix(mapName.Text);
        };
        embeddedSuffix.CheckedChanged += (_, _) => mapName.Text = WithSuffix(mapName.Text);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8) };
        root.Controls.Add(PathRow("Trackmania folder (contains Items\\):", tmFolder, BrowseFolder(tmFolder)));
        root.Controls.Add(OptionsGroup());
        root.Controls.Add(split);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);
        var menu = MenuBar();
        Controls.Add(menu);   // added after the Fill panel so it docks above it
        MainMenuStrip = menu;
        logTimer.Tick += (_, _) => ShowWaitingLines();
        Shown += async (_, _) =>
        {
            ShowChangesAtStart();
            await UpdateCheckAtStart();
        };

        Log("EmbedItems copies custom items and the files they use (textures, meshes, ...) into a map, so other players see them.");
        Log("Validate your map in the editor first. Don't open and save the embedded map in the editor afterwards: the game removes");
        Log("the extra files again (if it happens, just embed that map once more).");
        if (tm is null) Log("! Could not find your Trackmania folder. Please choose it at the top.");
        if (initialMap is not null) _ = Scan();
    }

    // --- layout ----------------------------------------------------------------------------------------------

    Control OptionsGroup()
    {
        var box = new GroupBox { Text = "Embed options", Dock = DockStyle.Top, AutoSize = true };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        flow.Controls.AddRange([overwriteFromDisk, reembedAll, keepIcons, placeholders, new Label { Width = 30 }, saveAsNew, replaceOriginal]);
        box.Controls.Add(flow);
        new ToolTip().SetToolTip(overwriteFromDisk, "Items embedded by EmbedItems before are replaced by the current version from your Items folder.\n" +
                                                    "Off: they are kept as they are; only missing files are put back.");
        new ToolTip().SetToolTip(reembedAll, "Writes every file already in the map again, even when nothing changed:\n" +
                                             "item icons removed (unless kept), current compression. Makes maps embedded earlier smaller; their content stays the same.");
        new ToolTip().SetToolTip(keepIcons, "For sharing items through the map: items extracted from it have their icon in the editor.\n" +
                                            "Makes the map a bit bigger. Items embedded without icon before get it back from your Items folder.");
        new ToolTip().SetToolTip(placeholders, "For maps several people edit: items that use extra files are replaced by boxes of the same size,\n" +
                                               "which the editor keeps on every save, also for people without the items.\n" +
                                               "When the map is finished, embed it with this off: the real items from your Items folder come back.");
        return box;
    }

    MenuStrip MenuBar()
    {
        var help = new ToolStripMenuItem("Help");
        help.DropDownItems.Add("Check for updates", null, (_, _) => _ = CheckForUpdates(manual: true));
        help.DropDownItems.Add(checkForUpdates);
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("Changelog", null, (_, _) => ShowChanges(ReadChangelog(), "EmbedItems changelog", offerDontShow: false));
        help.DropDownItems.Add(showChanges);
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("About EmbedItems", null, (_, _) => ShowAbout());

        showChanges.Checked = settings.ShowChangesAfterUpdate;
        showChanges.ToolTipText = "After an update, the first start shows what changed in the new version.";
        showChanges.CheckedChanged += (_, _) =>
        {
            settings.ShowChangesAfterUpdate = showChanges.Checked;
            settings.Save();
        };

        checkForUpdates.Checked = settings.CheckForUpdates == true;
        checkForUpdates.ToolTipText = "Asks GitHub once a day whether a newer version exists (a normal web request, no personal data).\n" +
                                      "Nothing is downloaded: an entry at the right of the menu bar appears when there is a new version.";
        checkForUpdates.CheckedChanged += (_, _) =>
        {
            settings.CheckForUpdates = checkForUpdates.Checked;
            settings.Save();
        };
        updateAvailable.Click += (_, _) => { if (updateAvailable.Tag is string url) OpenUrl(url); };

        var menu = new MenuStrip { ShowItemToolTips = true };
        menu.Items.Add(help);
        menu.Items.Add(updateAvailable);
        return menu;
    }

    const string Author = "Achioto";
    const string AuthorGitHub = "https://github.com/AchimBunke";
    const string RepoUrl = "https://github.com/AchimBunke/EmbedItems";
    const string DiscordUrl = "";   // invite or profile link; the line is hidden while empty

    /// <summary>Small About window with clickable links (a MessageBox can't show links).</summary>
    void ShowAbout()
    {
        var version = UpdateChecker.CurrentVersion();
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16), AutoSize = true };
        layout.Controls.Add(new Label { Text = $"EmbedItems {(version is null ? "(local build)" : version.ToString(3))}", AutoSize = true, Font = headerFont });
        layout.Controls.Add(new Label { Text = "Embeds custom items and the files they use into Trackmania maps.", AutoSize = true, Margin = new Padding(3, 6, 3, 12) });
        layout.Controls.Add(new Label { Text = $"Made by {Author}", AutoSize = true });
        layout.Controls.Add(Link("GitHub: " + AuthorGitHub, AuthorGitHub));
        if (DiscordUrl.Length > 0) layout.Controls.Add(Link("Discord: " + DiscordUrl, DiscordUrl));
        layout.Controls.Add(Link("Source code, releases and issues: " + RepoUrl, RepoUrl));

        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right, Margin = new Padding(3, 16, 3, 3) };
        layout.Controls.Add(ok);

        using var dialog = new Form
        {
            Text = "About EmbedItems", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, AcceptButton = ok, CancelButton = ok,
        };
        dialog.Controls.Add(layout);
        dialog.ShowDialog(this);
    }

    /// <summary>
    /// After an update (a newer version than the one that ran last): shows what changed since then. Nothing at the
    /// first start (a new user gets no changelog) and in local builds (no version).
    /// </summary>
    void ShowChangesAtStart()
    {
        if (UpdateChecker.CurrentVersion() is not { } current) return;
        var lastRun = UpdateChecker.ParseTag(settings.LastRunVersion);
        if (lastRun == current) return;

        settings.LastRunVersion = current.ToString(3);
        settings.Save();
        if (lastRun is null || lastRun > current || !settings.ShowChangesAfterUpdate) return;

        var changes = Changelog.Between(ReadChangelog(), lastRun, current);
        if (changes.Count > 0) ShowChanges(changes, $"What's new in EmbedItems {current.ToString(3)}", offerDontShow: true);
    }

    static List<Changelog.Entry> ReadChangelog()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("CHANGELOG.md");
        return stream is null ? [] : Changelog.Parse(new StreamReader(stream).ReadToEnd());
    }

    /// <summary>Changelog window. offerDontShow: adds "Don't show again", which turns off the window after updates.</summary>
    void ShowChanges(List<Changelog.Entry> entries, string title, bool offerDontShow)
    {
        var text = new TextBox
        {
            Text = entries.Count > 0 ? Changelog.Format(entries) : "No changelog in this build.",
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            BackColor = SystemColors.Window, BorderStyle = BorderStyle.None, Margin = new Padding(12),
        };
        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
        var dontShow = new Button { Text = "Don't show again", AutoSize = true, DialogResult = DialogResult.Ignore, Visible = offerDontShow };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange([ok, dontShow]);

        using var dialog = new Form
        {
            Text = title, Size = new Size(620, 420), MinimizeBox = false, ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent, AcceptButton = ok, CancelButton = ok, Font = Font,
        };
        var padding = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        padding.Controls.Add(text);
        dialog.Controls.Add(padding);
        dialog.Controls.Add(buttons);
        dialog.Shown += (_, _) => text.Select(0, 0);   // no selected text when it opens

        if (dialog.ShowDialog(this) == DialogResult.Ignore)
        {
            showChanges.Checked = false;   // saves the setting (CheckedChanged)
            Log("Changes after updates won't be shown anymore. Turn them back on under Help.");
        }
    }

    static LinkLabel Link(string text, string url)
    {
        var link = new LinkLabel { Text = text, AutoSize = true };
        link.LinkClicked += (_, _) => OpenUrl(url);
        return link;
    }

    static void OpenUrl(string url) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>
    /// First start: asks whether to check for updates. Afterwards checks at most once a day if enabled, and otherwise
    /// shows what the last check found.
    /// </summary>
    async Task UpdateCheckAtStart()
    {
        if (settings.CheckForUpdates is null)
        {
            settings.CheckForUpdates = MessageBox.Show(this,
                "Check for new versions of EmbedItems when it starts?\n\n" +
                "It asks GitHub at most once a day and sends no personal data. Nothing is downloaded automatically:\n" +
                "an entry at the right of the menu bar appears when there is a new release.\n" +
                "You can change this at any time under Help.",
                "EmbedItems", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            settings.Save();
            checkForUpdates.Checked = settings.CheckForUpdates.Value;
        }
        if (settings.CheckForUpdates != true) return;

        if (settings.LastUpdateCheck is { } last && DateTime.UtcNow - last < TimeSpan.FromDays(1))
            ShowUpdate(UpdateChecker.ParseTag(settings.LatestVersion));
        else
            await CheckForUpdates(manual: false);
    }

    /// <summary>Asks GitHub for the latest version. manual: report every outcome in the messages, not only a new version.</summary>
    async Task CheckForUpdates(bool manual)
    {
        var latest = await UpdateChecker.GetLatestAsync();
        if (latest is not null)
        {
            settings.LastUpdateCheck = DateTime.UtcNow;
            settings.LatestVersion = latest.ToString(3);
            settings.Save();
        }
        bool isNew = ShowUpdate(latest);
        if (!manual) return;

        var current = UpdateChecker.CurrentVersion();
        if (latest is null) Log("! Could not reach GitHub to check for updates.");
        else if (isNew) Log($"EmbedItems {latest.ToString(3)} is available: click it at the right of the menu bar.");
        else if (current is null) Log($"Local build: no version to compare. The latest release is {latest.ToString(3)}.");
        else Log($"You have the latest version ({current.ToString(3)}).");
    }

    /// <summary>Shows the menu-bar entry if latest is newer than this program. Returns whether it is.</summary>
    bool ShowUpdate(Version? latest)
    {
        var current = UpdateChecker.CurrentVersion();
        bool isNew = latest is not null && current is not null && UpdateChecker.IsNewer(latest, current);
        updateAvailable.Visible = isNew;
        if (isNew)
        {
            updateAvailable.Text = $"⬆ EmbedItems {latest!.ToString(3)} available";
            updateAvailable.ToolTipText = "Opens the release page on GitHub";
            updateAvailable.Tag = UpdateChecker.ReleaseUrl(latest);
        }
        return isNew;
    }

    TabPage MapTab()
    {
        var page = new TabPage("Map");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.Controls.Add(PathRow("Map:", mapPath, BrowseMap(), Action("Scan", () => Scan()), showAllFiles));
        new ToolTip().SetToolTip(showAllFiles, "Also lists every file in the map's embedded files (textures, images, meshes, materials, ...):\n" +
                                               "under each item the files it uses, at the end the files no placed item uses.");
        showAllFiles.CheckedChanged += (_, _) => FillItems();
        layout.Controls.Add(items);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        bottom.Controls.AddRange([new Label { Text = "New map name:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) }]);
        mapName.Width = 250;
        mapName.Dock = DockStyle.None;
        bottom.Controls.Add(mapName);
        bottom.Controls.Add(embeddedSuffix);
        bottom.Controls.Add(Action("Embed", EmbedMap));
        bottom.Controls.Add(new Label { Width = 40 });
        bottom.Controls.Add(Action("Extract items...", Extract));
        bottom.Controls.Add(overwriteOnExtract);
        var restore = Action("Restore items", Restore);
        new ToolTip().SetToolTip(restore, "The opposite of embedding, for editing the map again: placeholders and embedded items become\n" +
                                          "the items in your Items folder, nothing is embedded. Items you don't have stay as they are.\n" +
                                          $"Saved as <name>{Restorer.Suffix}.Map.Gbx, or over the original map if that is chosen above.");
        bottom.Controls.Add(restore);
        layout.Controls.Add(bottom);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.Controls.Add(layout);
        return page;
    }

    TabPage FolderTab()
    {
        var page = new TabPage("Folder");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.Controls.Add(PathRow("Folder:", scanFolder, BrowseFolder(scanFolder), Action("Scan folder", ScanFolder)));
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        filters.Controls.AddRange([new Label { Text = "List maps with:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }, filterNotEmbedded, filterMissing, filterOutdated]);
        layout.Controls.Add(filters);
        layout.Controls.Add(maps);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        bottom.Controls.Add(Button("Select all", () => SetAllChecked(true)));
        bottom.Controls.Add(Button("Select none", () => SetAllChecked(false)));
        bottom.Controls.Add(new Label { Width = 40 });
        bottom.Controls.Add(Action("Embed selected", EmbedSelected));
        bottom.Controls.Add(folderSuffix);
        layout.Controls.Add(bottom);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.Controls.Add(layout);
        return page;
    }

    TabPage WatchTab()
    {
        var page = new TabPage("Watch");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.Controls.Add(PathRow("Maps folder:", watchFolder, BrowseFolder(watchFolder), watchButton));
        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Text = "While watching, every map you save in the editor (below this folder) is embedded automatically,\n" +
                   "using the embed options above. Leave this window open while you map.",
        });
        layout.Controls.Add(watchSuffix);
        watchButton.Click += (_, _) => ToggleWatch();
        page.Controls.Add(layout);
        return page;
    }

    /// <summary>
    /// Right-click menu (Show in Explorer, Copy path) and double-click to open in Explorer, for a list whose
    /// rows carry their file path in Tag.
    /// </summary>
    void AddPathMenu(ListView list, bool includeMap)
    {
        string? Selected() => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as string : null;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Show in Explorer", null, (_, _) => ShowInExplorer(Selected()));
        menu.Items.Add("Copy path", null, (_, _) => { if (Selected() is { } p) Clipboard.SetText(p); });
        if (includeMap)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Show map in Explorer", null, (_, _) => ShowInExplorer(mapPath.Text));
        }
        menu.Opening += (_, e) => e.Cancel = Selected() is null && !includeMap;
        list.ContextMenuStrip = menu;
        list.DoubleClick += (_, _) => ShowInExplorer(Selected());
    }

    /// <summary>Opens Explorer with the file selected (or its folder, if the file doesn't exist).</summary>
    void ShowInExplorer(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (File.Exists(path))
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
        {
            Log($"! {Path.GetFileName(path)} is not in that folder (it may only exist embedded in the map). Opening the folder.");
            System.Diagnostics.Process.Start("explorer.exe", $"\"{dir}\"");
        }
        else Log($"! Not found on disk: {path} (it may only exist embedded in the map).");
    }

    static ListView NewList(params (string Title, int Width)[] columns)
    {
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        foreach (var (title, width) in columns) list.Columns.Add(title, width);
        return list;
    }

    static Control PathRow(string label, TextBox box, params Control[] buttons)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 + buttons.Length };
        row.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        row.Controls.Add(box);
        foreach (var b in buttons) row.Controls.Add(b);
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < buttons.Length; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return row;
    }

    static Button Button(string text, Action onClick)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>A button that runs work in the background; all such buttons are disabled while one runs.</summary>
    Button Action(string text, Func<Task> work)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += async (_, _) => await work();
        actionButtons.Add(b);
        return b;
    }

    Button BrowseFolder(TextBox target) => Button("...", () =>
    {
        using var dialog = new FolderBrowserDialog { InitialDirectory = target.Text };
        if (dialog.ShowDialog(this) == DialogResult.OK) target.Text = dialog.SelectedPath;
    });

    Button BrowseMap() => Button("...", () =>
    {
        using var dialog = new OpenFileDialog { Filter = "Trackmania maps (*.Map.Gbx)|*.Map.Gbx", InitialDirectory = SafeDir(mapPath.Text) ?? SafeDir(scanFolder.Text) };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            mapPath.Text = dialog.FileName;
            _ = Scan();
        }
    });

    static string? SafeDir(string path) =>
        Directory.Exists(path) ? path : File.Exists(path) ? Path.GetDirectoryName(path) : null;

    // --- actions ---------------------------------------------------------------------------------------------

    /// <summary>Scans the map and fills the item list. quiet: refresh the list only (after embedding).</summary>
    async Task Scan(bool quiet = false)
    {
        if (!TryGetInputs(out var tm, needMap: true)) return;
        var path = mapPath.Text;
        var options = Options();
        var plan = await Run(quiet ? null : $"Scan {Path.GetFileName(path)}", () =>
        {
            var p = MapPlanner.Plan(path, tm, options);
            if (!quiet) foreach (var line in PlanText.Describe(p)) Log(line);
            return p;
        }, reportDone: !quiet);
        if (plan is null) return;

        shownPlan = plan;
        shownTm = tm;
        FillItems();
        if (scannedMap != path)   // a different map: start from its own name again
        {
            scannedMap = path;
            mapName.Text = WithSuffix(plan.MapName);
        }
    }

    /// <summary>Fills the item list from the last scan; with "Show all files" also each item's files and the map's other files.</summary>
    void FillItems()
    {
        if (shownPlan is not { } plan || shownTm is not { } tm) return;
        items.BeginUpdate();
        items.Items.Clear();
        // a file several items use is stored once in the map: full row under the first item, short ones under the others
        var files = plan.Items.ToDictionary(i => i, plan.FilesOf);
        var users = files.Values.SelectMany(f => f.Select(x => x.Entry).Distinct(StringComparer.OrdinalIgnoreCase))
                         .GroupBy(e => e, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var firstUser = new Dictionary<string, ItemPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in plan.Items)
        {
            var row = new ListViewItem(["Items\\" + PathUtils.ToRef(item.OriginalPath), PlanText.StateLabel(item.State), item.PlacedCount.ToString(), item.Summary])
            {
                Tag = tm.DiskPath(item.OriginalPath),   // for "Show in Explorer" / "Copy path"
            };
            if (item.State == ItemState.CannotEmbed) row.ForeColor = Color.Firebrick;
            else if (item.Changes) row.ForeColor = Color.DarkGreen;
            row.ToolTipText = string.Join("\n", item.Notes.Concat(item.PathNotes));
            items.Items.Add(row);
            if (showAllFiles.Checked)
                foreach (var file in files[item])
                {
                    if (firstUser.TryGetValue(file.Entry, out var first))
                    {
                        items.Items.Add(SharedRow(file, first, tm));
                        continue;
                    }
                    firstUser[file.Entry] = item;
                    items.Items.Add(FileRow(file, tm, users.GetValueOrDefault(file.Entry)));
                }
        }
        if (showAllFiles.Checked && plan.OtherFiles() is { Count: > 0 } others)
        {
            items.Items.Add(new ListViewItem(["Files no placed item uses", "", "", "older copies are removed when embedding, files of others are left alone"])
            {
                Font = new Font(items.Font, FontStyle.Bold),
            });
            foreach (var file in others) items.Items.Add(FileRow(file, tm));
        }
        items.ShowItemToolTips = true;
        items.EndUpdate();
    }

    /// <summary>A file listed again under another item that uses it: stored once, the full row is under the first one.</summary>
    static ListViewItem SharedRow(MapFile file, ItemPlan first, TrackmaniaFolder tm) =>
        new(["      Items\\" + PathUtils.ToRef(file.Entry), "shared", "", $"same file as under Items\\{PathUtils.ToRef(first.OriginalPath)}, stored once"])
        {
            Tag = tm.DiskPath(file.Original ?? file.Entry),
            ForeColor = Color.DarkGray,
        };

    /// <summary>users: how many items use the file (more than one: it says it is shared).</summary>
    static ListViewItem FileRow(MapFile file, TrackmaniaFolder tm, int users = 1)
    {
        var what = PlanText.Size(file.Size);
        if (users > 1) what += $", shared by {users} items (stored once)";
        if (file.Original is not null) what += $", from Items\\{PathUtils.ToRef(file.Original)}";
        if (file.State == MapFileState.Missing) what = "not in the map";
        var name = file.InItems ? "Items\\" + PathUtils.ToRef(file.Entry) : PathUtils.ToRef(file.Entry);
        return new ListViewItem(["      " + name, PlanText.FileStateLabel(file.State), "", what])
        {
            Tag = file.InItems ? tm.DiskPath(file.Original ?? file.Entry) : Path.Combine(tm.Root, PathUtils.ToRef(file.Entry)),
            ForeColor = file.State switch
            {
                MapFileState.WillAdd or MapFileState.WillUpdate => Color.SeaGreen,
                MapFileState.WillRemove or MapFileState.Missing => Color.DarkOrange,
                _ => Color.DimGray,
            },
        };
    }

    string? scannedMap;
    string Suffix => Embedder.Suffix(placeholders.Checked);

    /// <summary>The map name with the suffix of the current mode at the end, or with none if the box is off (never two).</summary>
    string WithSuffix(string name)
    {
        name = Embedder.WithoutSuffix(name);
        return embeddedSuffix.Checked && name.Length > 0 ? name + Suffix : name;   // empty = name stays unchanged
    }

    async Task EmbedMap()
    {
        if (!TryGetInputs(out var tm, needMap: true)) return;
        var path = mapPath.Text;
        var options = Options() with { MapName = mapName.Text.Trim() };
        if (options.ReplaceOriginal && !Confirm($"Replace the original map file?\n{path}")) return;
        await Run($"Embed {Path.GetFileName(path)}", () => Embedder.EmbedFile(path, tm, options, Log));
        await Scan(quiet: true);
    }

    async Task Extract()
    {
        if (!TryGetInputs(out var tm, needMap: true)) return;
        using var dialog = new FolderBrowserDialog
        {
            Description = "Folder to extract into (normally your Items folder). Items go to their original place below it.",
            InitialDirectory = tm.ItemsPath,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = mapPath.Text;
        var target = dialog.SelectedPath;
        var options = new ExtractOptions { Overwrite = overwriteOnExtract.Checked };
        await Run($"Extract {Path.GetFileName(path)} into {target}", () => Extractor.Extract(path, target, tm, options, Log));
    }

    async Task Restore()
    {
        if (!TryGetInputs(out var tm, needMap: true)) return;
        var path = mapPath.Text;
        var output = replaceOriginal.Checked ? path : Restorer.OutputPath(path);
        // unlike an embedded copy, a restored map is one people go on editing: never replace it silently
        if (File.Exists(output) && !Confirm($"Replace this map file?\n{output}")) return;
        await Run($"Restore {Path.GetFileName(path)}", () =>
        {
            // a running Watch must not embed it right away
            if (Restorer.Restore(path, output, tm, Log)) watcher?.Ignore(output);
            return true;
        });
        await Scan(quiet: true);
    }

    async Task ScanFolder()
    {
        if (!TryGetInputs(out var tm, needMap: false)) return;
        var folder = scanFolder.Text;
        if (!Directory.Exists(folder)) { Log("! Folder not found: " + folder); return; }
        var filter = (filterNotEmbedded.Checked ? ScanFilter.NotEmbedded : 0)
                   | (filterMissing.Checked ? ScanFilter.MissingFiles : 0)
                   | (filterOutdated.Checked ? ScanFilter.Outdated : 0);
        var options = Options();
        var found = await Run($"Scan folder {folder}", () => FolderScanner.Scan(folder, tm, options, filter, Log));
        if (found is null) return;

        maps.Items.Clear();
        foreach (var m in found)
        {
            var row = new ListViewItem([m.MapName, m.Error is null ? m.Summary : "can't read: " + m.Error, m.MapPath])
            {
                Tag = m.MapPath,
                Checked = m.NeedsWork,
            };
            if (m.Error is not null) row.ForeColor = Color.Firebrick;
            maps.Items.Add(row);
        }
    }

    async Task EmbedSelected()
    {
        if (!TryGetInputs(out var tm, needMap: false)) return;
        var selected = maps.CheckedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToList();
        if (selected.Count == 0) { Log("No maps selected."); return; }
        var options = Options() with { AddNameSuffix = folderSuffix.Checked };
        if (options.ReplaceOriginal && !Confirm($"Replace the original files of {selected.Count} map(s)?")) return;
        await Run($"Embed {selected.Count} selected map(s)", () =>
        {
            foreach (var path in selected)
            {
                try { Embedder.EmbedFile(path, tm, options, Log); }
                catch (Exception ex) { Log($"Error: {Path.GetFileName(path)}: {ex.Message}"); }
            }
            return true;
        });
    }

    void ToggleWatch()
    {
        if (watcher is not null)
        {
            watcher.Dispose();
            watcher = null;
            watchButton.Text = "Start watching";
            Log("Stopped watching.");
            return;
        }
        if (!TryGetInputs(out var tm, needMap: false)) return;
        var folder = watchFolder.Text;
        if (!Directory.Exists(folder)) { Log("! Folder not found: " + folder); return; }

        var gate = new object();
        watcher = new MapWatcher(folder, path =>
        {
            lock (gate)   // one map at a time, with the options as they are right now
            {
                var options = (EmbedOptions)Invoke(() => Options() with { AddNameSuffix = watchSuffix.Checked });
                try
                {
                    Log("");
                    Log($"▶ You saved {Path.GetFileName(path)}, embedding it");
                    if (Embedder.EmbedFile(path, tm, options, Log) is { } written) watcher?.Ignore(written);
                    Log("Done.");
                }
                catch (Exception ex) { Log($"Error: {Path.GetFileName(path)}: {ex.Message}"); }
            }
        });
        watchButton.Text = "Stop watching";
        Log($"Watching {folder}. Every map you save there is embedded.");
    }

    // --- helpers ---------------------------------------------------------------------------------------------

    EmbedOptions Options() => new()
    {
        OverwriteFromDisk = overwriteFromDisk.Checked,
        ReplaceOriginal = replaceOriginal.Checked,
        ReembedAll = reembedAll.Checked,
        KeepIcons = keepIcons.Checked,
        Placeholders = placeholders.Checked,
    };

    bool TryGetInputs(out TrackmaniaFolder tm, bool needMap)
    {
        tm = null!;
        if (!Directory.Exists(Path.Combine(tmFolder.Text, "Items")))
        {
            Log("! Choose your Trackmania folder at the top (the folder that contains Items\\).");
            return false;
        }
        if (needMap && !File.Exists(mapPath.Text))
        {
            Log("! Choose a map first.");
            return false;
        }
        tm = new TrackmaniaFolder(tmFolder.Text);
        return true;
    }

    bool Confirm(string question) =>
        MessageBox.Show(this, question, "EmbedItems", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

    void SetAllChecked(bool value)
    {
        foreach (ListViewItem i in maps.Items) i.Checked = value;
    }

    /// <summary>
    /// Runs work in the background with the action buttons disabled. Returns default on error (logged).
    /// A title starts the output with an empty line and a "▶ title" header, so operations are easy to tell apart.
    /// </summary>
    async Task<T?> Run<T>(string? title, Func<T> work, bool reportDone = true)
    {
        if (title is not null)
        {
            if (log.TextLength > 0 || !logQueue.IsEmpty) Log("");
            Log("▶ " + title);
        }
        foreach (var b in actionButtons) b.Enabled = false;
        UseWaitCursor = true;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = await Task.Run(work);
            if (reportDone) Log($"Done ({watch.Elapsed.TotalSeconds:0.0} s).");
            return result;
        }
        catch (Exception ex)
        {
            Log("Error: " + ex.Message);
            return default;
        }
        finally
        {
            foreach (var b in actionButtons) b.Enabled = true;
            UseWaitCursor = false;
        }
    }

    // Messages wait in a queue, and a timer shows them one after another.
    readonly ConcurrentQueue<string> logQueue = new();
    readonly System.Windows.Forms.Timer logTimer = new() { Interval = 15 };
    int logStartPending;

    void Log(string line)
    {
        logQueue.Enqueue(line);
        if (!InvokeRequired) logTimer.Start();
        else if (Interlocked.Exchange(ref logStartPending, 1) == 0)
            BeginInvoke(() =>
            {
                Interlocked.Exchange(ref logStartPending, 0);
                logTimer.Start();
            });
    }

    /// <summary>
    /// Shows the next waiting line, or several when many are waiting: 700 lines take 1 to 2 seconds. Several lines are
    /// added as one block of RTF, because adding thousands one by one keeps the window busy for minutes.
    /// </summary>
    void ShowWaitingLines()
    {
        var lines = new List<string>();
        for (int n = Math.Max(1, logQueue.Count / 20); n > 0 && logQueue.TryDequeue(out var line); n--) lines.Add(line);
        if (lines.Count == 0) { logTimer.Stop(); return; }

        SendMessage(log.Handle, WM_SETREDRAW, 0, 0);
        log.Select(log.TextLength, 0);
        log.SelectedRtf = ToRtf(lines);
        SendMessage(log.Handle, WM_SETREDRAW, 1, 0);
        log.ScrollToCaret();
        log.Invalidate();
    }

    /// <summary>One paragraph per line, in its color; headers in their own font. RTF font sizes are half points.</summary>
    string ToRtf(List<string> lines)
    {
        var colors = lines.Select(LineColor).Distinct().ToList();
        var rtf = new StringBuilder($@"{{\rtf1{{\fonttbl{{\f0 {log.Font.Name};}}{{\f1 {headerFont.Name};}}}}{{\colortbl;");
        foreach (var c in colors) rtf.Append($@"\red{c.R}\green{c.G}\blue{c.B};");
        rtf.Append('}');
        foreach (var line in lines)
        {
            rtf.Append(line.StartsWith('▶') ? $@"\f1\b\fs{headerFont.Size * 2:0}" : $@"\f0\b0\fs{log.Font.Size * 2:0}");
            rtf.Append($@"\cf{colors.IndexOf(LineColor(line)) + 1} ");
            foreach (var c in line)
            {
                if (c is '\\' or '{' or '}') rtf.Append('\\').Append(c);
                else if (c > 126) rtf.Append($@"\u{(short)c}?");
                else rtf.Append(c);
            }
            rtf.Append(@"\par ");
        }
        return rtf.Append('}').ToString();
    }

    const int WM_SETREDRAW = 0x000B;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    readonly Font headerFont = new("Segoe UI", 10f, FontStyle.Bold);

    // Colors follow the text conventions of PlanText / Embedder (warnings start with "!").
    static Color LineColor(string line)
    {
        var t = line.TrimStart();
        if (t.StartsWith('▶')) return Color.SteelBlue;
        if (t.StartsWith("Error") || t.Contains("can't be embedded")) return Color.Firebrick;
        if (t.StartsWith('!')) return Color.DarkOrange;
        if (t.StartsWith("Done") || t.StartsWith("Saved ")) return Color.ForestGreen;
        if (t.StartsWith("- ")) return Color.DimGray;
        return SystemColors.WindowText;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        watcher?.Dispose();
        logTimer.Dispose();
        base.OnFormClosed(e);
    }
}
