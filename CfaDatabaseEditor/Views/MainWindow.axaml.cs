using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using CfaDatabaseEditor.Controls;
using CfaDatabaseEditor.Models;
using CfaDatabaseEditor.Services;
using CfaDatabaseEditor.ViewModels;

namespace CfaDatabaseEditor.Views;

public partial class MainWindow : Window
{
    private static readonly KeyModifiers PlatformCommandKey =
        OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private bool _suppressCardStatChange;

    private const double DefaultLeftPanelWidth = 260;
    private const double DefaultRightPanelWidth = 310;
    private const double DefaultPreviewImageHeight = 440;

    public MainWindow()
    {
        InitializeComponent();

        // Register shortcuts in the tunnel phase so they work regardless of
        // which control currently has focus (TextBox, NumericUpDown, etc.).
        AddHandler(KeyDownEvent, OnWindowKeyDownTunnel, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        CardStatEditor.ValueChanged += OnCardStatValueChanged;

        RestoreLayout();
    }

    private void RestoreLayout()
    {
        var layout = ConfigService.Load().Layout;
        if (layout == null) return;

        if (layout.LeftPanelWidth.HasValue)
            MainContentGrid.ColumnDefinitions[0].Width = new GridLength(layout.LeftPanelWidth.Value, GridUnitType.Pixel);
        if (layout.RightPanelWidth.HasValue)
            MainContentGrid.ColumnDefinitions[4].Width = new GridLength(layout.RightPanelWidth.Value, GridUnitType.Pixel);
        if (layout.PreviewImageHeight.HasValue)
            PreviewGrid.RowDefinitions[0].Height = new GridLength(layout.PreviewImageHeight.Value, GridUnitType.Pixel);
    }

    private void SaveLayout()
    {
        var config = ConfigService.Load();
        config.Layout = new LayoutConfig
        {
            LeftPanelWidth = MainContentGrid.ColumnDefinitions[0].ActualWidth,
            RightPanelWidth = MainContentGrid.ColumnDefinitions[4].ActualWidth,
            PreviewImageHeight = PreviewGrid.RowDefinitions[0].ActualHeight
        };
        ConfigService.Save(config);
    }

    /// <summary>
    /// Set once the pending save has finished and we are re-issuing the close.
    /// </summary>
    private bool _closeApproved;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        SaveLayout();

        // SaveAsync writes the card files synchronously, but the MD5 checksum
        // regeneration that follows runs after an await - and those .md5sums files
        // are what the client's Autoupdater reads. Closing mid-flight killed that
        // step, so hold the window open until the save has actually finished.
        if (!_closeApproved && DataContext is MainWindowViewModel vm && vm.SaveCommand.IsRunning)
        {
            e.Cancel = true;
            base.OnClosing(e);

            vm.StatusText = "Finishing save before closing...";
            try
            {
                var pending = vm.SaveCommand.ExecutionTask;
                if (pending != null) await pending;
            }
            catch
            {
                // SaveAsync already reports failures through StatusText
            }

            _closeApproved = true;
            Close();
            return;
        }

        base.OnClosing(e);
    }

    private void ApplyDefaultLayout()
    {
        MainContentGrid.ColumnDefinitions[0].Width = new GridLength(DefaultLeftPanelWidth, GridUnitType.Pixel);
        MainContentGrid.ColumnDefinitions[4].Width = new GridLength(DefaultRightPanelWidth, GridUnitType.Pixel);
        PreviewGrid.RowDefinitions[0].Height = new GridLength(DefaultPreviewImageHeight, GridUnitType.Pixel);
    }

    private void OnWindowKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != PlatformCommandKey) return;

        switch (e.Key)
        {
            case Key.O:
                OnOpenDatabaseClick(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.S:
                if (DataContext is MainWindowViewModel vmS)
                    vmS.SaveCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.D:
                if (DataContext is MainWindowViewModel vmD)
                    vmD.DuplicateCardCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.R:
                OnReloadDatabaseClick(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.F:
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
                break;
        }
    }

    private async void OnOpenDatabaseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var path = await PickFolderAsync();
        if (path == null) return;
        await vm.LoadFromPathAsync(path);
        RebuildCustomFactionMenuItems(vm);
        UpdateCustomFactionUnicodeMenuState();
    }

    private async void OnReloadDatabaseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        await vm.ReloadDatabaseAsync();
        RebuildCustomFactionMenuItems(vm);
        UpdateCustomFactionUnicodeMenuState();
    }

    private void OnRecentMenuOpened(object? sender, RoutedEventArgs e)
    {
        RecentMenu.Items.Clear();
        var recent = Services.ConfigService.GetRecentFolders();
        if (recent.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = "(empty)", IsEnabled = false });
            return;
        }

        foreach (var folder in recent)
        {
            var item = new MenuItem { Header = folder };
            item.Click += async (_, _) =>
            {
                if (DataContext is not MainWindowViewModel vm) return;
                await vm.LoadFromPathAsync(folder);
                RebuildCustomFactionMenuItems(vm);
                UpdateCustomFactionUnicodeMenuState();
            };
            RecentMenu.Items.Add(item);
        }
    }

    private async void OnReplaceImageDiskClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.SelectedCard == null) return;

        var path = await PickImageFileAsync();
        if (path == null) return;
        vm.ReplaceImageFromFile(path);
    }

    private async void OnReplaceImageClipboardClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.SelectedCard == null) return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null)
        {
            await ShowImageErrorAsync("Clipboard is not available.");
            return;
        }

        var bytes = await TryReadClipboardImageAsync(clipboard);
        if (bytes == null)
        {
            await ShowImageErrorAsync("No image found in clipboard.");
            return;
        }

        vm.ReplaceImageFromBytes(bytes);
    }

    private async void OnReplaceImageUrlClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.SelectedCard == null) return;

        var url = await PromptForUrlAsync();
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            using var http = new System.Net.Http.HttpClient();
            http.Timeout = TimeSpan.FromSeconds(20);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("CfaDatabaseEditor/1.0");
            var bytes = await http.GetByteArrayAsync(url.Trim());
            if (bytes.Length == 0)
            {
                await ShowImageErrorAsync("Downloaded image is empty.");
                return;
            }
            vm.ReplaceImageFromBytes(bytes);
        }
        catch (Exception ex)
        {
            await ShowImageErrorAsync($"Could not fetch image:\n{ex.Message}");
        }
    }

    private static async Task<byte[]?> TryReadClipboardImageAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        // Try common image formats. Order matters — prefer lossless PNG when available.
        string[] candidates = { "image/png", "PNG", "image/jpeg", "JPEG", "image/bmp", "DeviceIndependentBitmap", "Bitmap" };

        try
        {
#pragma warning disable CS0618 // Avalonia 11.3 deprecated string-keyed clipboard APIs in favor of DataFormat-typed ones; the string overloads still work cross-platform.
            var available = await clipboard.GetFormatsAsync();
            foreach (var fmt in candidates)
            {
                if (!available.Contains(fmt, StringComparer.OrdinalIgnoreCase)) continue;
                var data = await clipboard.GetDataAsync(fmt);
                if (data is byte[] bytes && bytes.Length > 0)
                    return bytes;
            }
#pragma warning restore CS0618
        }
        catch
        {
            // Fall through and return null
        }
        return null;
    }

    private async Task<string?> PromptForUrlAsync()
    {
        string? result = null;
        var dialog = new Window
        {
            Title = "Load Image from URL",
            Width = 480,
            Height = 160,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "Paste an image URL:", FontSize = 12 });
        var input = new TextBox { Watermark = "https://..." };
        panel.Children.Add(input);

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        var ok = new Button { Content = "Load", Width = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        ok.Click += (_, _) => { result = input.Text; dialog.Close(); };
        cancel.Click += (_, _) => { result = null; dialog.Close(); };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        dialog.Content = panel;
        dialog.Opened += (_, _) => input.Focus();
        await dialog.ShowDialog(this);
        return result;
    }

    private async Task ShowImageErrorAsync(string message)
    {
        var dialog = new Window
        {
            Title = "Image Error",
            Width = 380,
            Height = 160,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 14 };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontSize = 13
        });
        var ok = new Button
        {
            Content = "OK",
            Width = 80,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true
        };
        ok.Click += (_, _) => dialog.Close();
        panel.Children.Add(ok);
        dialog.Content = panel;
        await dialog.ShowDialog(this);
    }

    private async Task<string?> PickFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select CFA Database Folder",
            AllowMultiple = false
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickImageFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Card Image",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.webp" } }
            }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private void RebuildCustomFactionMenuItems(MainWindowViewModel vm)
    {
        // Remove dynamic faction items added by previous rebuilds.
        var toRemove = NewCardMenu.Items.OfType<Control>()
            .Where(c => c.Tag is string s && (s == "custom" || s == "builtin-dynamic"
                                              || s == "custom-sep" || s == "builtin-dynamic-sep"))
            .ToList();
        foreach (var item in toRemove)
            NewCardMenu.Items.Remove(item);

        // Built-in dynamic factions (from NoUse.txt CustomFaction array) — only those
        // with an associated text file are actionable as a "new card" target.
        var builtInDynamic = ClanRegistry.DynamicBuiltInFactions
            .Where(f => !string.IsNullOrEmpty(f.FileName))
            .ToList();
        if (builtInDynamic.Count > 0)
        {
            NewCardMenu.Items.Add(new Separator { Tag = "builtin-dynamic-sep" });
            foreach (var faction in builtInDynamic)
            {
                var suffix = faction.Type == FactionType.Nation ? " [Nation]" : " [Clan]";
                NewCardMenu.Items.Add(new MenuItem
                {
                    Header = faction.Name + suffix,
                    Command = vm.AddNewCardCommand,
                    CommandParameter = faction,
                    Tag = "builtin-dynamic"
                });
            }
        }

        var customFactions = ClanRegistry.CustomFactions;
        if (customFactions.Count == 0) return;

        NewCardMenu.Items.Add(new Separator { Tag = "custom-sep" });
        foreach (var faction in customFactions)
        {
            var suffix = faction.Type == FactionType.Nation ? " [Nation]" : " [Clan]";
            NewCardMenu.Items.Add(new MenuItem
            {
                Header = faction.Name + suffix,
                Command = vm.AddNewCardCommand,
                CommandParameter = faction,
                Tag = "custom"
            });
        }
    }

    private async void OnCustomFactionsClick(object? sender, RoutedEventArgs e)
    {
        await ShowFactionsDialogAsync(FactionsWindowMode.Custom);
    }

    private async void OnBuiltInFactionsClick(object? sender, RoutedEventArgs e)
    {
        await ShowFactionsDialogAsync(FactionsWindowMode.BuiltIn);
    }

    private async Task ShowFactionsDialogAsync(FactionsWindowMode mode)
    {
        if (DataContext is not MainWindowViewModel vm || !vm.Database.IsLoaded) return;

        var dialog = new CustomFactionsWindow();
        dialog.SetDatabase(vm.Database, mode);
        await dialog.ShowDialog(this);

        if (dialog.WasModified)
        {
            vm.RefreshAfterCustomFactionChange();
            RebuildCustomFactionMenuItems(vm);
            UpdateCustomFactionUnicodeMenuState();
            foreach (var picker in this.GetVisualDescendants().OfType<FactionPicker>())
                picker.RefreshOptions();
            vm.StatusText = mode == FactionsWindowMode.BuiltIn
                ? "Built-in factions updated. Save the database to persist."
                : "Custom factions updated. Save the database to persist.";
        }
    }

    // ── Custom faction encoding toggle ──

    /// <summary>
    /// Syncs the Tools menu checkbox with global.CustomFactionUTF8 as loaded from
    /// Custom Overrides.txt. Disabled when there is nothing to apply an encoding to.
    /// </summary>
    private void UpdateCustomFactionUnicodeMenuState()
    {
        if (DataContext is not MainWindowViewModel vm || !vm.Database.IsLoaded)
        {
            CustomFactionUnicodeMenuItem.IsEnabled = false;
            CustomFactionUnicodeMenuItem.IsChecked = false;
            return;
        }

        CustomFactionUnicodeMenuItem.IsEnabled = vm.Database.HasCustomFactions;
        CustomFactionUnicodeMenuItem.IsChecked = vm.Database.IsCustomFactionUtf8;
    }

    private async void OnCustomFactionUnicodeToggled(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || !vm.Database.IsLoaded ||
            vm.Database.TextPath is not { } textPath)
        {
            UpdateCustomFactionUnicodeMenuState();
            return;
        }

        // ToggleType="CheckBox" flips IsChecked before Click fires, so the new value
        // is the state the user is asking for.
        bool wantUtf8 = CustomFactionUnicodeMenuItem.IsChecked;

        // A successful switch rewrites files on disk, and every card string in memory
        // was decoded with the *previous* encoding — so the database must be reloaded.
        // Refuse while edits are pending rather than silently discarding them.
        if (vm.Database.HasUnsavedChanges)
        {
            await ShowMessageAsync("Unsaved Changes",
                "Save the database before changing the custom faction encoding.\n\n" +
                "Converting rewrites the faction files on disk and reloads the database, " +
                "which would discard your unsaved edits.");
            UpdateCustomFactionUnicodeMenuState();
            return;
        }

        bool applied;
        try
        {
            applied = wantUtf8
                ? await EnableCustomFactionUnicodeAsync(vm, textPath)
                : await DisableCustomFactionUnicodeAsync(vm, textPath);
        }
        catch (Exception ex)
        {
            Program.Log?.WriteLine($"[ERROR] Custom faction encoding switch failed: {ex}");
            await ShowMessageAsync("Encoding Error", $"Could not change the encoding:\n\n{ex.Message}");
            UpdateCustomFactionUnicodeMenuState();
            return;
        }

        if (applied)
        {
            var status = vm.StatusText;
            await vm.ReloadDatabaseAsync();
            vm.StatusText = status;
            RebuildCustomFactionMenuItems(vm);
        }

        UpdateCustomFactionUnicodeMenuState();
    }

    /// <summary>
    /// Turns UTF-8 on. Files that are already valid UTF-8 (including pure ASCII) are
    /// left alone; anything still in Windows-1251 is converted after confirmation.
    /// Returns true when the flag was written and a reload is needed.
    /// </summary>
    private async Task<bool> EnableCustomFactionUnicodeAsync(MainWindowViewModel vm, string textPath)
    {
        var overrides = vm.Database.CustomOverrides;
        var scan = CustomFactionEncodingService.ScanUtf8Validity(textPath, overrides);

        if (!scan.IsClean)
        {
            bool proceed = await ConfirmAsync(
                "Convert to Unicode",
                $"{scan.Offenders.Count} custom faction file(s) are not valid UTF-8:\n\n" +
                scan.DescribeOffenders() +
                "\n\nConvert them from Windows-1251 to UTF-8 now?\nThis rewrites the files and cannot be undone.",
                "Convert");

            if (!proceed)
            {
                vm.StatusText = "Unicode not enabled — custom faction files left in Windows-1251.";
                return false;
            }

            int converted = CustomFactionEncodingService.ConvertToUtf8(textPath, overrides);
            vm.Database.SetCustomFactionUtf8Flag(true);
            vm.StatusText = $"Converted {converted} custom faction file(s) to UTF-8. global.CustomFactionUTF8 = true.";
            return true;
        }

        vm.Database.SetCustomFactionUtf8Flag(true);
        vm.StatusText = scan.ScannedFiles.Count == 0
            ? "global.CustomFactionUTF8 = true. No custom faction files found on disk."
            : $"global.CustomFactionUTF8 = true. All {scan.ScannedFiles.Count} custom faction file(s) already valid UTF-8 — left unchanged.";
        return true;
    }

    /// <summary>
    /// Turns UTF-8 off. Aborts when any scanned file holds a character Windows-1251
    /// cannot represent. Custom Overrides.txt is scanned but never re-encoded — the
    /// engine reads it with file_read_utf8() regardless of the flag.
    /// Returns true when the flag was written and a reload is needed.
    /// </summary>
    private async Task<bool> DisableCustomFactionUnicodeAsync(MainWindowViewModel vm, string textPath)
    {
        var overrides = vm.Database.CustomOverrides;
        var scan = CustomFactionEncodingService.ScanWin1251Compatibility(textPath, overrides);

        if (!scan.IsClean)
        {
            await ShowMessageAsync("Cannot Convert",
                "Cannot convert to Windows-1251 encoding, defaulting back to Unicode.\n\n" +
                "These files contain characters Windows-1251 cannot represent:\n\n" +
                scan.DescribeOffenders());
            vm.StatusText = "Cannot convert to Windows-1251 — custom factions kept in UTF-8.";
            return false;
        }

        int converted = CustomFactionEncodingService.ConvertToWin1251(textPath, overrides);
        vm.Database.SetCustomFactionUtf8Flag(false);
        vm.StatusText = converted == 0
            ? "global.CustomFactionUTF8 = false. All custom faction files were ASCII — no rewrite needed."
            : $"Converted {converted} custom faction file(s) to Windows-1251. global.CustomFactionUTF8 = false.";
        return true;
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontSize = 13
        });
        var ok = new Button
        {
            Content = "OK",
            Width = 90,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true
        };
        ok.Click += (_, _) => dialog.Close();
        panel.Children.Add(ok);
        dialog.Content = panel;
        await dialog.ShowDialog(this);
    }

    private async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        bool confirmed = false;
        var dialog = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontSize = 13
        });
        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        var ok = new Button { Content = confirmText, Width = 110, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 90, IsCancel = true };
        ok.Click += (_, _) => { confirmed = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        await dialog.ShowDialog(this);
        return confirmed;
    }

    private void OnCardStatValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_suppressCardStatChange) return;
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.SelectedCard == null || !vm.SelectedCard.IsCustomCard) return;

        var newId = (int)(e.NewValue ?? 0);
        var oldId = (int)(e.OldValue ?? 0);
        if (newId == oldId) return;

        // When a different card is selected, the binding pushes Card.CardStat → NumericUpDown.Value.
        // At that point Card.CardStat already equals newId. Skip — this is not a user edit.
        if (vm.SelectedCard.CardStat == newId) return;

        var error = vm.Database.TryChangeCustomCardId(vm.SelectedCard, newId);
        if (error != null)
        {
            // Revert to old value
            _suppressCardStatChange = true;
            CardStatEditor.Value = oldId;
            _suppressCardStatChange = false;
            vm.StatusText = error;
            return;
        }

        vm.MarkCardModified();
        vm.RefreshCardList();
        vm.SelectedCard = vm.Database.AllCards.FirstOrDefault(c => c.CardStat == newId);
        vm.StatusText = $"Card ID changed from {oldId} to {newId}";
    }

    /// <summary>
    /// Shows a dialog to prompt the user for the first custom card ID.
    /// Returns the chosen value, or null if cancelled.
    /// </summary>
    public static async Task<int?> PromptCustomCardStartIdAsync(Window owner)
    {
        int? result = null;

        var dialog = new Window
        {
            Title = "Custom Card Start ID",
            Width = 380,
            Height = 190,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var panel = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 10
        };

        panel.Children.Add(new TextBlock
        {
            Text = "Enter the starting card ID for custom cards.\nCustom cards will be numbered from this value.\nUse 20000+ to avoid conflicts with built-in cards.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontSize = 13
        });

        var numUpDown = new NumericUpDown
        {
            Value = 25000,
            Minimum = 100,
            Maximum = 31999,
            FormatString = "0",
            Width = 150,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
        };
        panel.Children.Add(numUpDown);

        var buttonPanel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };

        var okButton = new Button { Content = "OK", Width = 80 };
        var cancelButton = new Button { Content = "Cancel", Width = 80 };

        okButton.Click += (_, _) =>
        {
            result = (int)(numUpDown.Value ?? 25000);
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        buttonPanel.Children.Add(okButton);
        buttonPanel.Children.Add(cancelButton);
        panel.Children.Add(buttonPanel);

        dialog.Content = panel;
        await dialog.ShowDialog(owner);
        return result;
    }

    // ── Git handlers ──

    private async void OnGitFetchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        vm.StatusText = "Fetching...";
        var result = await vm.Git.FetchAsync();
        if (result.Success)
        {
            await vm.RefreshGitStatusAsync();
            vm.StatusText = "Fetch completed.";
        }
        else
        {
            vm.StatusText = $"Fetch failed: {result.Error.Trim()}";
        }
    }

    private async void OnGitPullClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        vm.StatusText = "Pulling...";
        var result = await vm.Git.PullAsync();
        if (result.Success)
        {
            vm.StatusText = "Pull completed. Reloading database...";
            await vm.ReloadDatabaseAsync();
            await vm.RefreshGitStatusAsync();
        }
        else
        {
            vm.StatusText = $"Pull failed: {result.Error.Trim()}";
        }
    }

    private async void OnGitPushClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        vm.StatusText = "Pushing...";
        var result = await vm.Git.PushAsync();
        if (result.Success)
        {
            await vm.RefreshGitStatusAsync();
            vm.StatusText = "Push completed.";
        }
        else
        {
            vm.StatusText = $"Push failed: {result.Error.Trim()}";
        }
    }

    private async void OnGitCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var commitWindow = new GitCommitWindow(vm.Git);
        await commitWindow.ShowDialog(this);
        if (commitWindow.FilesWereDiscarded)
        {
            await vm.ReloadDatabaseAsync();
        }
        else if (commitWindow.CommitWasMade)
        {
            await vm.RefreshGitStatusAsync();
            vm.StatusText = "Commit created.";
        }
    }

    private async void OnGitCheckoutClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var branchWindow = new GitBranchWindow(vm.Git);
        await branchWindow.ShowDialog(this);
        if (branchWindow.CheckedOutBranch != null)
        {
            vm.StatusText = $"Switched to {branchWindow.CheckedOutBranch}. Reloading database...";
            await vm.ReloadDatabaseAsync();
            await vm.RefreshGitStatusAsync();
        }
        else if (branchWindow.CreatedBranch != null)
        {
            await vm.RefreshGitStatusAsync();
            vm.StatusText = $"Created and switched to {branchWindow.CreatedBranch}.";
        }
    }

    private async void OnGitRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        await vm.RefreshGitStatusAsync();
        vm.StatusText = "Git status refreshed.";
    }

    private async void OnGitBranchClick(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        // Clicking the branch name in the status bar opens the checkout window
        await OnGitCheckoutClickAsync();
    }

    private async Task OnGitCheckoutClickAsync()
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var branchWindow = new GitBranchWindow(vm.Git);
        await branchWindow.ShowDialog(this);
        if (branchWindow.CheckedOutBranch != null)
        {
            vm.StatusText = $"Switched to {branchWindow.CheckedOutBranch}. Reloading database...";
            await vm.ReloadDatabaseAsync();
            await vm.RefreshGitStatusAsync();
        }
        else if (branchWindow.CreatedBranch != null)
        {
            await vm.RefreshGitStatusAsync();
            vm.StatusText = $"Created and switched to {branchWindow.CreatedBranch}.";
        }
    }

    private void OnAutoPreformatClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.SelectedCard == null || string.IsNullOrEmpty(vm.SelectedCard.CardText)) return;

        var text = vm.SelectedCard.CardText;

        // Separate Brackets
        text = Regex.Replace(text, @"([\]\)]{1})([\[\(]{1})", "$1 $2");

        // Replace bullet points with Win-1251 middle dot (•) and add space after them
        text = text.Replace("・", "•");
        text = Regex.Replace(text, @"(•)(\S)", "$1 $2");

        // [AUTO] -> AUTO, [ACT] -> ACT, [CONT] -> CONT
        text = text.Replace("[AUTO]", "AUTO");
        text = text.Replace("[ACT]", "ACT");
        text = text.Replace("[CONT]", "CONT");

        // [COST][ -> COST [
        text = text.Replace("[COST]", "COST");

        // [1/Turn] -> 1/Turn, [1/Fight] -> 1/Fight
        text = text.Replace("[1/Turn]", "1/Turn");
        text = text.Replace("[1/Fight]", "1/Fight");

        // [Power] -> power, [Shield] -> shield, [Critical] -> critical
        text = text.Replace("[Power]", "power");
        text = text.Replace("[Shield]", "shield");
        text = text.Replace("[Critical]", "critical");

        // [Stand] -> stand, [Rest] -> rest
        text = text.Replace("[Stand]", "stand");
        text = text.Replace("[Rest]", "rest");

        // :RC: -> RC, :VC: -> VC, :GC: -> GC
        text = text.Replace(":RC:", "RC");
        text = text.Replace(":VC:", "VC");
        text = text.Replace(":GC:", "GC");

        // (RC) -> RC, (VC) -> VC, (GC) -> GC
        text = text.Replace("(RC)", "RC");
        text = text.Replace("(VC)", "VC");
        text = text.Replace("(GC)", "GC");

        // Soul-Blast -> Soul Blast, Counter-Charge -> Counter Charge, etc.
        text = Regex.Replace(text, @"(Soul|Counter|Energy)-(Blast|Charge)", "$1 $2");

        // :\w -> : \w  (colon immediately followed by a word character, add space)
        text = Regex.Replace(text, @":(\S)", ": $1");

        // (\d) -> \d  (single digit in parentheses, remove the parens)
        text = Regex.Replace(text, @"\((\d)\)", "$1");

        vm.SelectedCard.CardText = text;
    }

    private void OnScrollToTopClick(object? sender, RoutedEventArgs e)
    {
        CardListBox.ScrollIntoView(CardListBox.Items.Cast<object>().FirstOrDefault()!);
    }

    private void OnScrollToBottomClick(object? sender, RoutedEventArgs e)
    {
        CardListBox.ScrollIntoView(CardListBox.Items.Cast<object>().LastOrDefault()!);
    }

    private void OnExitClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnEnSyncClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.Database.IsLoaded)
        {
            var syncWindow = new EnSyncWindow();
            syncWindow.SetDatabase(vm.Database, new ImageService(vm.Database));
            syncWindow.Show();
        }
    }

    private void OnJpArchiveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.Database.IsLoaded)
        {
            var archiveWindow = new JpArchiveWindow();
            archiveWindow.SetDatabase(vm.Database, new ImageService(vm.Database));
            archiveWindow.Closed += (_, _) =>
            {
                if (archiveWindow.CardsWereAdded)
                {
                    vm.RefreshCardList();
                    vm.StatusText = "Cards added from JP archive. Save the database to persist.";
                }
            };
            archiveWindow.Show();
        }
    }

    // ── Deploy handlers ──

    private async void OnDeployClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (!vm.Database.IsLoaded || vm.Database.RootPath == null) return;

        var config = ConfigService.Load();
        var cfaPath = config.LocalCfaPath;

        if (string.IsNullOrEmpty(cfaPath) || !Directory.Exists(cfaPath))
        {
            cfaPath = await PromptForCfaPathAsync();
            if (cfaPath == null) return;
            config = ConfigService.Load();
            config.LocalCfaPath = cfaPath;
            ConfigService.Save(config);
        }

        await RunDeployAsync(vm, vm.Database.RootPath, cfaPath);
    }

    private async void OnChooseLocalCfaClick(object? sender, RoutedEventArgs e)
    {
        var cfaPath = await PromptForCfaPathAsync();
        if (cfaPath == null) return;

        var config = ConfigService.Load();
        config.LocalCfaPath = cfaPath;
        ConfigService.Save(config);

        if (DataContext is MainWindowViewModel vm)
            vm.StatusText = $"Local CFA path set: {cfaPath}";
    }

    private async Task<string?> PromptForCfaPathAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Vanguard.exe",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Vanguard.exe") { Patterns = new[] { "Vanguard.exe" } },
                new FilePickerFileType("Executables") { Patterns = new[] { "*.exe" } }
            }
        });
        if (files.Count == 0) return null;
        var localPath = files[0].TryGetLocalPath();
        if (localPath == null) return null;
        return Path.GetDirectoryName(localPath);
    }

    private async Task RunDeployAsync(MainWindowViewModel vm, string sourceRoot, string cfaPath)
    {
        try
        {
            vm.StatusText = "Deploying...";
            var progress = new Progress<string>(s => vm.StatusText = s);
            var stats = await DeployService.DeployAsync(sourceRoot, cfaPath, vm.UpdateOldSprites, progress);
            vm.StatusText =
                $"Deploy complete. Text files: {stats.TextFiles}, " +
                $"new sprites: {stats.NewSprites}, updated: {stats.UpdatedSprites}, skipped: {stats.SkippedSprites}.";

            var launch = await ConfirmLaunchAsync();
            if (launch) LaunchVanguard(cfaPath, vm);
        }
        catch (Exception ex)
        {
            vm.StatusText = $"Deploy failed: {ex.Message}";
        }
    }

    private static void LaunchVanguard(string cfaPath, MainWindowViewModel vm)
    {
        var exe = Path.Combine(cfaPath, "Vanguard.exe");
        if (!File.Exists(exe))
        {
            vm.StatusText = $"Vanguard.exe not found in {cfaPath}";
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = cfaPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            vm.StatusText = $"Failed to launch Vanguard: {ex.Message}";
        }
    }

    private async Task<bool> ConfirmLaunchAsync()
    {
        var result = false;
        var dialog = new Window
        {
            Title = "Launch CFA",
            Width = 320,
            Height = 140,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = "Deployment complete. Launch CFA now?", FontSize = 13 });

        var buttonPanel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        var yes = new Button { Content = "Yes", Width = 80, IsDefault = true };
        var no = new Button { Content = "No", Width = 80, IsCancel = true };
        yes.Click += (_, _) => { result = true; dialog.Close(); };
        no.Click += (_, _) => { result = false; dialog.Close(); };
        buttonPanel.Children.Add(yes);
        buttonPanel.Children.Add(no);
        panel.Children.Add(buttonPanel);
        dialog.Content = panel;
        await dialog.ShowDialog(this);
        return result;
    }

    private void OnResetLayoutClick(object? sender, RoutedEventArgs e)
    {
        ApplyDefaultLayout();
        SaveLayout();
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        var about = new Window
        {
            Title = "About CFA Database Editor",
            Width = 380,
            Height = 200,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var panel = new StackPanel
        {
            Margin = new Avalonia.Thickness(24),
            Spacing = 8,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };

        panel.Children.Add(new TextBlock
        {
            Text = "CFA Database Editor",
            FontSize = 18,
            FontWeight = Avalonia.Media.FontWeight.Bold
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Version 1.3.0 beta",
            FontSize = 13,
            Foreground = Avalonia.Media.Brushes.Gray
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Developed by Sieg, 2026",
            FontSize = 13,
            Margin = new Avalonia.Thickness(0, 4, 0, 0)
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Database editor and EN sync tool for Cardfight!! Area.",
            FontSize = 12,
            Foreground = Avalonia.Media.Brushes.Gray,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 8, 0, 0)
        });

        about.Content = panel;
        await about.ShowDialog(this);
    }
}
