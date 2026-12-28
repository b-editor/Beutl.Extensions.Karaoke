using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Beutl.Controls;
using Beutl.Controls.PropertyEditors;
using FluentIcons.Avalonia.Fluent;
using FluentIcons.Common;

namespace Beutl.Extensions.Karaoke.Editing;

/// <summary>
/// Builds the parts of a tool tab from Beutl's own controls and themes, by the rules of Beutl's
/// docs/development/ui-design.md: values are fields with their names inside, and lines divide sections.
/// </summary>
internal static class BeutlUi
{
    /// <summary>What a tool tab leaves between its edge and its content, and between two fields.</summary>
    public const double Gap = 8;

    /// <summary>Where the text in a field starts and ends, from the edge of the field.</summary>
    public const double FieldTextInset = 11;

    /// <summary>The bar at the top of a tool tab: a title, then actions on the right.</summary>
    public static ToolTabBar ToolBar(Control content) => new() { Content = content };

    public static TextBlock BarTitle(string text)
    {
        var title = new TrimmedTextBlock { Text = text, TextWrapping = TextWrapping.NoWrap };
        return WithResource(title, StyledElement.ThemeProperty, "ToolTabBarTitleTextBlockTheme");
    }

    /// <summary>An icon-only button with its name as the tooltip, like the buttons in Beutl's tool bars.</summary>
    public static Button IconButton(Icon icon, string name, Action onClick)
    {
        var button = new Button
        {
            VerticalAlignment = VerticalAlignment.Center,
            Content = new FluentIcon { Icon = icon, FontSize = 16 },
        };
        WithResource(button, StyledElement.ThemeProperty, "ToolTabBarIconButtonTheme");
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button TextButton(string text, Action onClick, bool accent = false)
    {
        var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        if (accent)
            button.Classes.Add("accent");
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Small text in the theme's secondary text colour.</summary>
    public static TextBlock Secondary(string? text = null)
    {
        var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        return WithResource(block, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
    }

    /// <summary>What belongs together, below a line that divides it from what is above and, if it has one, a title.</summary>
    public static Border Section(Control content, string? title = null, bool first = false)
    {
        if (title != null)
        {
            TextBlock heading = Secondary(title);
            heading.Height = 32;
            heading.Padding = new Thickness(0, 6, 0, 0);
            content = new StackPanel { Children = { heading, content } };
        }

        var section = new Border
        {
            Padding = title != null ? new Thickness(Gap, 6, Gap, Gap) : new Thickness(Gap),
            BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
            Child = content,
        };
        return WithResource(section, Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
    }

    /// <summary>Turns a text box into a field of one line, with its name inside at the start and the text at the end.</summary>
    public static TextBox TextField(string name, TextBox box, Control? end = null)
    {
        box.Tag = name;
        box.InnerRightContent = end;
        return WithResource(box, StyledElement.ThemeProperty, "PropertyFieldNamedTextBox");
    }

    /// <summary>A field for text of several lines, below its name in the same box.</summary>
    public static Border MultilineField(string name, TextBox box)
    {
        box.TextWrapping = TextWrapping.Wrap;
        box.HorizontalContentAlignment = HorizontalAlignment.Left;
        box.VerticalContentAlignment = VerticalAlignment.Top;
        box.Margin = new Thickness(10, 0, 10, 8);
        AutomationProperties.SetName(box, name);
        WithResource(box, StyledElement.ThemeProperty, "PropertyFieldTextBox");

        TextBlock heading = FieldName(name);
        heading.Height = 30;
        heading.Padding = new Thickness(0, 6, 0, 0);
        Border field = Field(new StackPanel { Children = { heading, box } });

        // Only the field whose text is being edited has an outline.
        IDisposable? outline = null;
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != InputElementFocusWithin)
                return;

            outline?.Dispose();
            outline = box.IsKeyboardFocusWithin
                ? field.Bind(Border.BorderBrushProperty, field.GetResourceObservable("TextControlBorderBrushFocused"), BindingPriority.LocalValue)
                : null;
        };
        return field;
    }

    /// <summary>A field that opens a list of choices.</summary>
    public static Border ChoiceField(string name, ComboBox box)
    {
        box.Tag = name;
        AutomationProperties.SetName(box, name);
        return Field(WithResource(box, StyledElement.ThemeProperty, "PropertyFieldComboBox"));
    }

    /// <summary>A field that is on or off, which a click anywhere on it changes.</summary>
    public static Border SwitchField(string name, ToggleButton button)
    {
        button.Content = name;
        AutomationProperties.SetName(button, name);
        return Field(WithResource(button, StyledElement.ThemeProperty, "PropertyFieldToggleButton"));
    }

    /// <summary>A field that is a button as a whole: its name, then what a click does, and an icon at the end.</summary>
    public static Border ButtonField(string name, string action, Icon icon, Action onClick)
    {
        var glyph = new FluentIcon { Icon = icon, FontSize = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(glyph, Dock.Right);
        var inside = new PropertyFieldPanel
        {
            Margin = new Thickness(0, 0, 8, 0),
            Children = { FieldName(name), new TextBlock { Text = action, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } },
        };
        var button = new Button { Content = new DockPanel { Children = { glyph, inside } } };
        AutomationProperties.SetName(button, $"{name}: {action}");
        button.Click += (_, _) => onClick();
        return Field(WithResource(button, StyledElement.ThemeProperty, "PropertyFieldButton"));
    }

    /// <summary>The box of a field: a faint fill without a border.</summary>
    public static Border Field(Control content) =>
        WithResource(new Border { Child = content }, StyledElement.ThemeProperty, "PropertyFieldBorder");

    public static TextBlock FieldName(string name) =>
        WithResource(new TextBlock { Text = name }, StyledElement.ThemeProperty, "PropertyFieldName");

    /// <summary>Binds a property to a theme resource, so the control follows Beutl's theme and its light/dark switch.</summary>
    public static T WithResource<T>(T control, AvaloniaProperty property, string key)
        where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    private static AvaloniaProperty InputElementFocusWithin => Avalonia.Input.InputElement.IsKeyboardFocusWithinProperty;
}
