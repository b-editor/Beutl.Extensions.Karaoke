using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beutl.Extensibility;
using Beutl.Extensions.Karaoke.Localization;
using Beutl.Extensions.Karaoke.Lyrics;
using FluentIcons.Avalonia.Fluent;
using FluentIcons.Common;

namespace Beutl.Extensions.Karaoke.Editing;

/// <summary>Shows how many lines the lyrics have; they are edited in the "カラオケ字幕" tool tab.</summary>
[Export]
public sealed class LyricsPropertyEditorExtension : PropertyEditorExtension
{
    public override string Name => "Karaoke lyrics editor";

    public override string DisplayName => Strings.LyricsEditorName;

    protected override void RegisterEditors(PropertyEditorRegistry registry)
    {
        registry.Register<KaraokeLyrics, Context>(adapter => new Context(this, adapter), context => new Summary(context));
    }

    internal sealed class Context(PropertyEditorExtension extension, IPropertyAdapter<KaraokeLyrics> adapter) : IPropertyEditorContext
    {
        public PropertyEditorExtension Extension { get; } = extension;

        public IPropertyAdapter<KaraokeLyrics> Adapter { get; } = adapter;

        /// <summary>The editor hosting the property panel, or null where there is none (settings, node graph).</summary>
        public IEditorContext? EditorContext { get; private set; }

        /// <summary>The object whose lyrics the property holds; the tab opens for exactly this object.</summary>
        public Graphics.KaraokeDrawable? Owner =>
            (Adapter as Beutl.PropertyAdapters.EnginePropertyAdapter<KaraokeLyrics>)?.Object as Graphics.KaraokeDrawable;

        public void Accept(IPropertyEditorContextVisitor visitor)
        {
            visitor.Visit(this);
            if (visitor is IServiceProvider services)
                EditorContext = services.GetService(typeof(IEditorContext)) as IEditorContext;
        }

        public void WriteToJson(JsonObject json)
        {
        }

        public void ReadFromJson(JsonObject json)
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Looks like Beutl's own property editors where it is shown. In the element's property panel it is a field, a box
    /// with the name inside it that opens the tab wherever it is pressed. On the page with all properties it is a row:
    /// the name on the left, the value on the right, and room for the ⋮ menu the host gives its built-in editors.
    /// </summary>
    private sealed class Summary : UserControl
    {
        // Beutl's PropertyEditor: a 4px side margin, a 4px header inset, a splitter column, a 4px value margin,
        // and a 24px menu button with a 4px right margin.
        private const double MenuColumnWidth = 28;

        private readonly Context _context;
        private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _edit = new();
        private IDisposable? _subscription;

        public Summary(Context context)
        {
            _context = context;
            ToolTip.SetTip(_edit, Strings.EditLyricsTip);
            _edit.Click += (_, _) =>
            {
                if (_context.EditorContext is { } editor && _context.Owner is { } drawable)
                    KaraokeTabExtension.Open(editor, drawable);
            };
        }

        private Grid Row()
        {
            Margin = new Thickness(4, 0);
            MinWidth = 200;

            var header = new TextBlock
            {
                Text = _context.Adapter.DisplayName,
                Margin = new Thickness(4, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            if (_context.Adapter.Description is { Length: > 0 } description)
                ToolTip.SetTip(header, description);

            _count.Margin = new Thickness(2, 0, 0, 0);
            _edit.Content = Strings.Edit;
            _edit.VerticalAlignment = VerticalAlignment.Center;
            var value = new Grid
            {
                Margin = new Thickness(4),
                MinWidth = 120,
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 4,
            };
            Grid.SetColumn(_edit, 1);
            value.Children.Add(_count);
            value.Children.Add(_edit);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions($"*,6,*,{MenuColumnWidth}") };
            Grid.SetColumn(value, 2);
            row.Children.Add(header);
            row.Children.Add(value);
            return row;
        }

        // Laid out like Beutl's field that opens a tool tab, with its themes, which Beutl provides at run time.
        private Border Field()
        {
            var name = new TextBlock { Text = _context.Adapter.DisplayName };
            BeutlUi.WithResource(name, ThemeProperty, "PropertyFieldName");
            var open = new TextBlock { Text = Strings.Edit, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            var icon = new FluentIcon { Icon = Icon.Open, FontSize = 16, Margin = new Thickness(0, 0, 9, 0) };
            BeutlUi.WithResource(open, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            BeutlUi.WithResource(icon, TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");

            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
            Control[] cells = [name, _count, open, icon];
            for (int i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                content.Children.Add(cells[i]);
            }

            _edit.Content = content;
            AutomationProperties.SetName(_edit, $"{_context.Adapter.DisplayName} {Strings.Edit}");
            BeutlUi.WithResource(_edit, ThemeProperty, "PropertyFieldButton");

            var box = new Border { Child = _edit };
            BeutlUi.WithResource(box, ThemeProperty, "PropertyFieldBorder");
            return box;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            // Beutl does not tell an extension's editor whether it is a field, so look for the panel that lays fields out.
            Content ??= this.GetVisualAncestors().Any(a => a.GetType().Name == "PropertyFieldsPanel") ? Field() : Row();
            // Accept runs after the control is created, so read the editor when the row is shown.
            _edit.IsEnabled = _context.EditorContext != null && _context.Owner != null;
            _subscription = _context.Adapter.GetObservable().Subscribe(new Observer(this));
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _subscription?.Dispose();
            _subscription = null;
        }

        private sealed class Observer(Summary owner) : IObserver<KaraokeLyrics?>
        {
            public void OnNext(KaraokeLyrics? value) =>
                Dispatcher.UIThread.Post(() => owner._count.Text = string.Format(Strings.LineCount, value?.Count ?? 0));

            public void OnError(Exception error)
            {
            }

            public void OnCompleted()
            {
            }
        }
    }
}
