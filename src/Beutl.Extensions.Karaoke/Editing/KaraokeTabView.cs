using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beutl.Controls;
using Beutl.Extensions.Karaoke.Localization;
using Beutl.Extensions.Karaoke.Lyrics;
using FluentIcons.Avalonia.Fluent;
using FluentIcons.Common;
using static Beutl.Extensions.Karaoke.Editing.BeutlUi;

namespace Beutl.Extensions.Karaoke.Editing;

/// <summary>
/// The view of the "カラオケ字幕" tool tab, laid out like Beutl's own tool tabs. It has two pages: the editor (the
/// line list and the selected line with its per-character timing) and the import page, which takes the whole tab
/// like a browser's download page. Its DataContext is a <see cref="KaraokeTabViewModel"/>.
/// </summary>
public sealed class KaraokeTabView : UserControl
{
    private const double StartWidth = 84;
    private const double EndWidth = 84;
    private const double TimingWidth = 72;
    private const double DetailWidth = 440;
    private const double WideLayoutMinWidth = 880;

    // Column header and about three rows: the list never shrinks below this when stacked.
    private const double ListPaneMinHeight = 150;

    private static readonly IValueConverter s_isZero = new FuncValueConverter<int, bool>(n => n == 0);

    private static readonly IValueConverter s_isPositive = new FuncValueConverter<int, bool>(n => n > 0);

    private readonly ListBox _list;
    private readonly Button _deleteButton;
    private readonly Button _locateButton;
    private readonly Grid _body;
    private readonly Control _detailNone;
    private readonly Control _detailMulti;
    private readonly TextBlock _detailMultiText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Control _detailSingle;
    private readonly Border _detailPane;
    private readonly Control _tapPanel;
    private readonly Control _timingTools;
    private readonly TextBlock _tapLine = new() { FontSize = 20, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _tapCount = Secondary();
    private readonly List<IDisposable> _subscriptions = [];
    private KaraokeTabViewModel? _viewModel;
    private bool _syncingSelection;
    private bool _wide = true;
    private bool _showDetail;
    private bool _layoutApplied;

    public KaraokeTabView()
    {
        _list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            Background = Brushes.Transparent,
            // A row has 2 px around its fill, which starts and ends where the fields do.
            Margin = new Thickness(Gap - 2, 0),
            ItemTemplate = new FuncDataTemplate<LyricRowViewModel>(BuildRow, supportsRecycling: true),
            [!ItemsControl.ItemsSourceProperty] = new Binding(nameof(KaraokeTabViewModel.Rows)),
        };
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(PaddingProperty, new Thickness(FieldTextInset, 4)),
                new Setter(MinHeightProperty, 0d),
            },
        });
        _list.KeyDown += OnListKeyDown;
        _list.SelectionChanged += OnSelectionChanged;
        _list.DoubleTapped += OnListDoubleTapped;

        _deleteButton = IconButton(Icon.Delete, Strings.DeleteShortcut, DeleteSelected);
        _deleteButton.IsEnabled = false;
        _locateButton = IconButton(Icon.TargetArrow, Strings.SelectInTimeline, () => ViewModel?.SelectTargetInTimeline());

        _detailNone = Secondary(Strings.SelectLine);
        _detailNone.Margin = new Thickness(Gap);
        _detailMulti = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(Gap),
            Spacing = Gap,
            Children = { _detailMultiText, TextButton(Strings.Delete, DeleteSelected) },
        };
        (_detailSingle, _tapPanel, _timingTools) = BuildDetailForm();

        // The fields lie on the bare panel, which a line divides from the list.
        _detailPane = new Border
        {
            IsVisible = false,
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = new Panel { Children = { _detailNone, _detailMulti, _detailSingle } },
            },
        };
        WithResource(_detailPane, Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");

        _body = new Grid();
        _body.Children.Add(BuildListPane());
        _body.Children.Add(_detailPane);
        _body[!IsVisibleProperty] = new Binding("Target.Value") { Converter = ObjectConverters.IsNotNull };

        var noTarget = new EmptyState
        {
            Icon = new FluentIcon { Icon = Icon.MusicNote1 },
            [!EmptyState.TitleProperty] = new Binding("TargetMessage.Value"),
            [!IsVisibleProperty] = new Binding("Target.Value") { Converter = ObjectConverters.IsNull },
        };

        TextBlock status = Secondary();
        status.Margin = new Thickness(Gap, Gap, Gap, 0);
        status[!TextBlock.TextProperty] = new Binding("Status.Value");
        status[!IsVisibleProperty] = new Binding("Status.Value") { Converter = StringConverters.IsNotNullOrEmpty };

        var content = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(status, Dock.Top);
        content.Children.Add(status);
        content.Children.Add(new Panel { Children = { _body, noTarget } });

        var editorPage = new DockPanel { LastChildFill = true };
        ToolTabBar bar = BuildEditorBar();
        DockPanel.SetDock(bar, Dock.Top);
        editorPage.Children.Add(bar);
        editorPage.Children.Add(content);
        editorPage[!IsVisibleProperty] = new Binding("IsImportPageOpen.Value") { Converter = BoolConverters.Not };

        Control importPage = BuildImportPage();
        importPage[!IsVisibleProperty] = new Binding("IsImportPageOpen.Value");

        Content = new Panel { Children = { editorPage, importPage } };

        // While tapping, T taps wherever the focus is in the tab.
        AddHandler(KeyDownEvent, OnTapKey, RoutingStrategies.Tunnel);

        ApplyLayout(wide: true, showDetail: false);
        UpdateDetail();
    }

    private KaraokeTabViewModel? ViewModel => DataContext as KaraokeTabViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel != null)
            _viewModel.RowFocusRequested -= OnRowFocusRequested;
        foreach (IDisposable subscription in _subscriptions)
            subscription.Dispose();
        _subscriptions.Clear();

        _viewModel = ViewModel;
        if (_viewModel != null)
        {
            _viewModel.RowFocusRequested += OnRowFocusRequested;
            // The tab does not follow the timeline selection; the locate button says which element it edits.
            _subscriptions.Add(_viewModel.TargetDescription.Subscribe(description =>
                ToolTip.SetTip(_locateButton, string.IsNullOrEmpty(description) ? Strings.SelectInTimeline : string.Format(Strings.SelectInTimelineDescription, description))));
            _subscriptions.Add(_viewModel.TotalCount.Subscribe(count => ApplyLayout(_wide, showDetail: count > 0)));
            _subscriptions.Add(_viewModel.TappingRow.Subscribe(_ => UpdateDetail()));
            _subscriptions.Add(_viewModel.TapState.Subscribe(UpdateTapLine));
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyLayout(e.NewSize.Width >= WideLayoutMinWidth, _showDetail);
    }

    // Side by side when there is room (the tab docks under the timeline by default), stacked when narrow.
    private void ApplyLayout(bool wide, bool showDetail)
    {
        if (_layoutApplied && _wide == wide && _showDetail == showDetail)
            return;

        _layoutApplied = true;
        _wide = wide;
        _showDetail = showDetail;
        Control list = _body.Children[0];
        Control detail = _detailPane;
        detail.IsVisible = showDetail;
        _detailPane.BorderThickness = wide ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
        if (wide)
        {
            _body.RowDefinitions = [];
            _body.ColumnDefinitions = new ColumnDefinitions(showDetail ? $"*,{DetailWidth}" : "*,0");
            Grid.SetRow(detail, 0);
            Grid.SetColumn(detail, 1);
        }
        else
        {
            // The list and the editor share the height and each scrolls; an Auto editor row would take all of it,
            // squeezing the list to nothing and cutting the editor off.
            _body.ColumnDefinitions = [];
            _body.RowDefinitions = showDetail
                ? [new RowDefinition(2, GridUnitType.Star) { MinHeight = ListPaneMinHeight }, new RowDefinition(3, GridUnitType.Star)]
                : new RowDefinitions("*,0");
            Grid.SetRow(detail, 1);
            Grid.SetColumn(detail, 0);
        }

        Grid.SetRow(list, 0);
        Grid.SetColumn(list, 0);
    }

    // ---------------------------------------------------------------- editor page

    private ToolTabBar BuildEditorBar()
    {
        TextBlock count = Secondary();
        count.VerticalAlignment = VerticalAlignment.Center;
        count.Margin = new Thickness(0, 0, 4, 0);
        count[!TextBlock.TextProperty] = new Binding("TotalCount.Value") { StringFormat = Strings.LineCount };

        var export = new MenuItem { Header = Strings.ExportLrcMenu };
        export.Click += (_, _) => ExportAsync();
        var clear = new MenuItem { Header = Strings.DeleteAll };
        clear.Click += (_, _) => ViewModel?.ClearAll();
        Button more = IconButton(Icon.MoreVertical, Strings.More, () => { });
        more.Flyout = new MenuFlyout { Items = { export, new Separator(), clear } };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                count,
                IconButton(Icon.Add, Strings.Add, () => ViewModel?.AddAtCurrentTime()),
                _deleteButton,
                IconButton(Icon.ArrowDownload, Strings.ImportLyrics, () => ViewModel?.OpenImportPage()),
                _locateButton,
                more,
            },
            [!IsVisibleProperty] = new Binding("Target.Value") { Converter = ObjectConverters.IsNotNull },
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(actions, 1);
        row.Children.Add(BarTitle(Strings.KaraokeTitle));
        row.Children.Add(actions);
        return ToolBar(row);
    }

    private Control BuildListPane()
    {
        Grid header = Columns(Secondary(Strings.Start), Secondary(Strings.End), Secondary(Strings.CharacterTiming), Secondary(Strings.Lyrics));
        header.Margin = new Thickness(Gap + FieldTextInset, Gap, Gap + FieldTextInset, 4);

        Button import = TextButton(Strings.ImportEllipsis, () => ViewModel?.OpenImportPage(), accent: true);
        import[!IsVisibleProperty] = new Binding("TotalCount.Value") { Converter = s_isZero };
        var empty = new EmptyState
        {
            Icon = new FluentIcon { Icon = Icon.MusicNote1 },
            Content = import,
            [!EmptyState.TitleProperty] = new Binding("EmptyMessage.Value"),
            [!IsVisibleProperty] = new Binding("EmptyMessage.Value") { Converter = StringConverters.IsNotNullOrEmpty },
        };

        var pane = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        pane.Children.Add(header);
        pane.Children.Add(new Panel { Children = { _list, empty } });
        return pane;
    }

    private static Grid Columns(params Control[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{StartWidth},{EndWidth},{TimingWidth},*") };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }

        return grid;
    }

    private static Control BuildRow(LyricRowViewModel row, INameScope scope)
    {
        TextBlock Cell(string path, bool secondary = false)
        {
            TextBlock cell = secondary ? Secondary() : new TextBlock();
            cell.FontSize = 14;
            cell.TextWrapping = TextWrapping.NoWrap;
            cell.VerticalAlignment = VerticalAlignment.Center;
            cell.TextTrimming = TextTrimming.CharacterEllipsis;
            cell[!TextBlock.TextProperty] = new Binding(path);
            return cell;
        }

        return Columns(
            Cell(nameof(LyricRowViewModel.StartText), secondary: true),
            Cell(nameof(LyricRowViewModel.EndText), secondary: true),
            Cell(nameof(LyricRowViewModel.TimingName), secondary: true),
            Cell(nameof(LyricRowViewModel.Text)));
    }

    private (Control Form, Control TapPanel, Control TimingTools) BuildDetailForm()
    {
        TextBox start = TextField(Strings.Start, Field(nameof(LyricRowViewModel.StartText)), FieldButtons(
            IconButton(Icon.ClockArrowDownload, Strings.SetToPlayhead, () => WithRow(r => ViewModel?.SetStartToPlayhead(r))),
            IconButton(Icon.ArrowStepIn, Strings.SeekToTime, () => WithRow(r => ViewModel?.Seek(r)))));
        TextBox end = TextField(Strings.End, Field(nameof(LyricRowViewModel.EndText)), FieldButtons(
            IconButton(Icon.ClockArrowDownload, Strings.SetToPlayhead, () => WithRow(r => ViewModel?.SetEndToPlayhead(r)))));
        TextBox text = TextField(Strings.Lyrics, Field(nameof(LyricRowViewModel.Text)));
        FieldsPanel.SetFillsRow(text, true);

        // Per-character timing: the runs as chips with their times, or a note that there are none.
        var segments = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = Gap, LineSpacing = Gap }),
            ItemTemplate = new FuncDataTemplate<LyricSegmentViewModel>(BuildSegmentChip, supportsRecycling: false),
            [!ItemsControl.ItemsSourceProperty] = new Binding(nameof(LyricRowViewModel.Segments)),
        };
        TextBox sungEnd = TextField(Strings.SungEnd, Field(nameof(LyricRowViewModel.SungEndText)));
        ToolTip.SetTip(sungEnd, Strings.SungEnd);
        var timed = new StackPanel
        {
            Spacing = Gap,
            Children = { segments, sungEnd },
            [!IsVisibleProperty] = new Binding(nameof(LyricRowViewModel.HasWordTiming)),
        };
        TextBlock untimed = Secondary(Strings.NotSet);
        untimed[!IsVisibleProperty] = new Binding(nameof(LyricRowViewModel.HasWordTiming)) { Converter = BoolConverters.Not };

        Button clearTiming = TextButton(Strings.ClearTiming, () => WithRow(r => ViewModel?.ClearWordTiming(r)));
        clearTiming[!IsVisibleProperty] = new Binding(nameof(LyricRowViewModel.HasWordTiming));
        Button tap = TextButton(Strings.TapTiming, () => WithRow(r => ViewModel?.StartTapping(r)), accent: true);
        ToolTip.SetTip(tap, Strings.TapTimingTip);
        var tools = new StackPanel
        {
            Spacing = Gap,
            Children =
            {
                timed,
                untimed,
                new WrapPanel
                {
                    ItemSpacing = Gap,
                    LineSpacing = Gap,
                    Children = { tap, TextButton(Strings.DistributeEvenly, () => WithRow(r => ViewModel?.DistributeEvenly(r))), clearTiming },
                },
            },
        };

        var prompt = new TextBlock { TextWrapping = TextWrapping.Wrap };
        prompt.Bind(TextBlock.TextProperty, new Binding("DataContext.TapPrompt.Value") { Source = this });
        Button hit = TextButton(Strings.TapShortcut, () => ViewModel?.Tap(), accent: true);
        hit.MinWidth = 120;
        _tapCount.VerticalAlignment = VerticalAlignment.Center;
        Border startsPlayback = SwitchField(Strings.TapStartsPlayback, new ToggleButton
        {
            [!ToggleButton.IsCheckedProperty] = new Binding("DataContext.TapStartsPlayback.Value") { Source = this, Mode = BindingMode.TwoWay },
        });
        ToolTip.SetTip(startsPlayback, Strings.TapStartsPlaybackTip);
        var tapPanel = new StackPanel
        {
            Spacing = Gap,
            Children =
            {
                _tapLine,
                prompt,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = Gap, Children = { hit, TextButton(Strings.Cancel, () => ViewModel?.CancelTapping()), _tapCount } },
                startsPlayback,
            },
        };

        var form = new StackPanel
        {
            Children =
            {
                Section(new FieldsPanel { Children = { start, end, text } }, first: true),
                Section(new Panel { Children = { tools, tapPanel } }, Strings.CharacterTiming),
            },
        };
        return (form, tapPanel, tools);
    }

    // The buttons at the end of a field. The middle of the last icon is 18 px from its edge, and the next one 28 px before it.
    private static StackPanel FieldButtons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, -7, 0) };
        panel.Children.AddRange(buttons);
        return panel;
    }

    private Control BuildSegmentChip(LyricSegmentViewModel segment, INameScope scope)
    {
        var character = new Button
        {
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = new TextBlock { FontSize = 20, [!TextBlock.TextProperty] = new Binding(nameof(LyricSegmentViewModel.Text)) },
        };
        WithResource(character, StyledElement.ThemeProperty, "ToolTabBarIconButtonTheme");
        ToolTip.SetTip(character, Strings.SeekToTime);
        character.Click += (_, _) =>
        {
            if (LrcWriter.TryParseTime(segment.TimeText, out TimeSpan time))
                ViewModel?.SeekTo(time);
        };

        TextBox time = Field(nameof(LyricSegmentViewModel.TimeText));
        time.Width = 84;
        AutomationProperties.SetName(time, $"{Strings.Start}: {segment.Text}");
        return new StackPanel { Spacing = 2, Children = { character, time } };
    }

    // The line with the timed part in the sung colour and the unit to tap next underlined.
    private void UpdateTapLine(TapProgress? state)
    {
        _tapLine.Inlines?.Clear();
        if (state == null)
            return;

        _tapLine.Inlines ??= [];
        var done = new Run(state.Text[..state.DoneChars]);
        done.Bind(TextElement.ForegroundProperty, _tapLine.GetResourceObservable("AccentTextFillColorPrimaryBrush"));
        _tapLine.Inlines.Add(done);
        if (state.CurrentLength > 0)
        {
            _tapLine.Inlines.Add(new Run(state.Text.Substring(state.DoneChars, state.CurrentLength))
            {
                TextDecorations = TextDecorations.Underline,
            });
        }

        var rest = new Run(state.Text[(state.DoneChars + state.CurrentLength)..]);
        rest.Bind(TextElement.ForegroundProperty, _tapLine.GetResourceObservable("TextFillColorSecondaryBrush"));
        _tapLine.Inlines.Add(rest);
        _tapCount.Text = string.Create(CultureInfo.InvariantCulture, $"{Math.Min(state.Tapped + 1, state.Total + 1)} / {state.Total + 1}");
    }

    private void WithRow(Action<LyricRowViewModel> action)
    {
        if (_detailSingle.DataContext is LyricRowViewModel row)
            action(row);
    }

    private static TextBox Field(string path)
    {
        var box = new TextBox
        {
            [!TextBox.TextProperty] = new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
        };
        // Beutl moves the focus on when Enter is pressed anywhere in a text box, and would take the key from the buttons
        // at its end.
        TextBoxAttachment.SetEnterDownBehavior(box, TextBoxAttachment.EnterBehaviorMode.None);
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && box.IsFocused)
            {
                e.Handled = true;
                BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty)?.UpdateSource();
            }
        }, RoutingStrategies.Tunnel);
        return box;
    }

    // ---------------------------------------------------------------- selection

    private IReadOnlyList<LyricRowViewModel> SelectedRows() =>
        _list.SelectedItems?.OfType<LyricRowViewModel>().ToArray() ?? [];

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
            return;

        // The editor still shows the previous line; save what was typed into it before it switches.
        LyricRowViewModel[] wanted = SelectedRows().ToArray();
        LyricLine[] wantedLines = wanted.Select(r => r.Line).ToArray();
        CommitPendingEdits();

        // Saving can move lines between rows (a start edit re-sorts the lyrics); keep the clicked lines selected.
        if (!wanted.Select(r => r.Line).SequenceEqual(wantedLines))
        {
            _syncingSelection = true;
            try
            {
                _list.SelectedItems!.Clear();
                foreach (LyricRowViewModel row in _list.Items.OfType<LyricRowViewModel>())
                {
                    if (wantedLines.Any(l => ReferenceEquals(l, row.Line)))
                        _list.SelectedItems.Add(row);
                }
            }
            finally
            {
                _syncingSelection = false;
            }
        }

        // Switching lines abandons a half-done tapping.
        if (_viewModel?.TappingRow.Value is { } tapping && !SelectedRows().Contains(tapping))
            _viewModel.CancelTapping();

        UpdateDetail();
    }

    private void OnRowFocusRequested(LyricRowViewModel row)
    {
        if (_syncingSelection)
            return;

        // Raised from inside a binding update; select once that update has finished.
        Dispatcher.UIThread.Post(() =>
        {
            if (!_list.Items.Contains(row))
                return;

            _list.SelectedItems!.Clear();
            _list.SelectedItem = row;
            _list.ScrollIntoView(row);
        });
    }

    private void UpdateDetail()
    {
        IReadOnlyList<LyricRowViewModel> rows = SelectedRows();
        _detailNone.IsVisible = rows.Count == 0;
        _detailMulti.IsVisible = rows.Count > 1;
        _detailMultiText.Text = string.Format(Strings.SelectedLineCount, rows.Count);
        _detailSingle.IsVisible = rows.Count == 1;
        _detailSingle.DataContext = rows.Count == 1 ? rows[0] : null;
        _deleteButton.IsEnabled = rows.Count > 0;

        bool tapping = rows.Count == 1 && ReferenceEquals(_viewModel?.TappingRow.Value, rows[0]);
        _tapPanel.IsVisible = tapping;
        _timingTools.IsVisible = !tapping;
    }

    private void CommitPendingEdits()
    {
        if (_detailSingle.DataContext is not LyricRowViewModel)
            return;

        _syncingSelection = true;
        try
        {
            foreach (TextBox box in _detailSingle.GetVisualDescendants().OfType<TextBox>().ToArray())
                BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty)?.UpdateSource();
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            DeleteSelected();
            e.Handled = true;
        }
    }

    private void OnTapKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.T && e.KeyModifiers == KeyModifiers.None && _viewModel?.TappingRow.Value != null)
        {
            _viewModel.Tap();
            e.Handled = true;
        }
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is { } vm && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is LyricRowViewModel row)
            vm.Seek(row);
    }

    private void DeleteSelected()
    {
        if (ViewModel is { } vm && SelectedRows() is { Count: > 0 } rows)
            vm.Delete(rows);
    }

    // ---------------------------------------------------------------- import page

    private Control BuildImportPage()
    {
        Border paste = MultilineField(Strings.Paste, new TextBox
        {
            AcceptsReturn = true,
            Height = 120,
            PlaceholderText = Strings.PastePlaceholder,
            [!TextBox.TextProperty] = new Binding("PastedText.Value") { Mode = BindingMode.TwoWay },
        });
        Button importPasted = TextButton(Strings.Import, () => ViewModel?.ImportPastedText(), accent: true);
        importPasted.HorizontalAlignment = HorizontalAlignment.Right;
        importPasted[!IsEnabledProperty] = new Binding("PastedText.Value") { Converter = StringConverters.IsNotNullOrEmpty };

        Border file = ButtonField(Strings.File, Strings.ChooseFile, Icon.FolderOpen, ImportAsync);
        ToolTip.SetTip(file, Strings.LyricsFileTypes);

        Border mode = ChoiceField(Strings.ExistingLyrics, new ComboBox
        {
            ItemsSource = new[] { Strings.Replace, Strings.Append },
            [!SelectingItemsControl.SelectedIndexProperty] = new Binding("ReplaceOnImport.Value") { Mode = BindingMode.TwoWay, Converter = ReplaceModeConverter.Instance },
        });

        // What is wrong, below the fields and under their names.
        TextBlock notice = Secondary();
        notice.Margin = new Thickness(FieldTextInset, -4, FieldTextInset, 0);
        WithResource(notice, TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        notice[!TextBlock.TextProperty] = new Binding("ImportNotice.Value");
        notice[!IsVisibleProperty] = new Binding("ImportNotice.Value") { Converter = StringConverters.IsNotNullOrEmpty };

        Border history = Section(
            new ItemsControl
            {
                ItemTemplate = new FuncDataTemplate<ImportJobViewModel>(BuildJob, supportsRecycling: false),
                [!ItemsControl.ItemsSourceProperty] = new Binding(nameof(KaraokeTabViewModel.ImportJobs)),
            },
            Strings.History);
        history[!IsVisibleProperty] = new Binding("ImportJobs.Count") { Converter = s_isPositive };

        return BuildPage(Strings.ImportLyrics, new StackPanel
        {
            Children =
            {
                Section(new StackPanel { Spacing = Gap, Children = { paste, importPasted, file, mode, notice } }, first: true),
                history,
            },
        });
    }

    // A full-tab page with a back button, like a browser's download page.
    private Control BuildPage(string title, Control content)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        TextBlock titleText = BarTitle(title);
        Grid.SetColumn(titleText, 1);
        row.Children.Add(IconButton(Icon.ArrowLeft, Strings.BackShortcut, () => ViewModel?.CloseImportPage()));
        row.Children.Add(titleText);
        ToolTabBar bar = ToolBar(row);

        var page = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content,
        });
        page.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                ViewModel?.CloseImportPage();
                e.Handled = true;
            }
        };
        return page;
    }

    private static Control BuildJob(ImportJobViewModel job, INameScope scope)
    {
        TextBlock message = Secondary();
        message[!TextBlock.TextProperty] = new Binding(nameof(ImportJobViewModel.Message));
        TextBlock caption = Secondary();
        caption[!TextBlock.TextProperty] = new Binding(nameof(ImportJobViewModel.Caption));
        var details = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TrimmedTextBlock { [!TextBlock.TextProperty] = new Binding(nameof(ImportJobViewModel.Title)) },
                caption,
                message,
            },
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(details);
        StatusLabel state = StateLabel(job);
        Grid.SetColumn(state, 1);
        row.Children.Add(state);

        row.Margin = new Thickness(0, 4, 0, 8);
        return row;
    }

    private static StatusLabel StateLabel(ImportJobViewModel job)
    {
        // As high as the first line of the row, which it says the state of.
        var label = new StatusLabel { VerticalAlignment = VerticalAlignment.Top };

        void Update()
        {
            (label.Text, label.Kind) = job.State switch
            {
                ImportJobState.Running => (Strings.JobRunning, StatusLabelKind.Accent),
                ImportJobState.Succeeded => (Strings.JobSucceeded, StatusLabelKind.Success),
                ImportJobState.Failed => (Strings.JobFailed, StatusLabelKind.Critical),
                _ => (Strings.JobCanceled, StatusLabelKind.Neutral),
            };
        }

        Update();
        job.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImportJobViewModel.State))
                Update();
        };
        return label;
    }

    // ---------------------------------------------------------------- files

    private async void ImportAsync()
    {
        if (ViewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.OpenLyricsFile,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Strings.LyricsFiles) { Patterns = ["*.lrc", "*.txt"] }, FilePickerFileTypes.All],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.ImportFile(path);
    }

    private async void ExportAsync()
    {
        if (ViewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.ExportLyrics,
            SuggestedFileName = "lyrics.lrc",
            DefaultExtension = "lrc",
            FileTypeChoices = [new FilePickerFileType(Strings.LrcFiles) { Patterns = ["*.lrc"] }],
        });
        if (file?.TryGetLocalPath() is { } path)
            vm.ExportFile(path);
    }

    /// <summary>"置き換える" (index 0) when imports replace the lyrics, "追加する" (index 1) when they add to them.</summary>
    private sealed class ReplaceModeConverter : IValueConverter
    {
        public static readonly ReplaceModeConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is false ? 1 : 0;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is int index ? index == 0 : BindingOperations.DoNothing;
    }
}
