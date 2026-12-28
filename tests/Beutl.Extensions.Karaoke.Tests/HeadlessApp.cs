using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Beutl.Controls;
using Beutl.Controls.Styling.Themes;
using Beutl.Extensions.Karaoke.Tests;
using FluentAvalonia.Styling;

[assembly: AvaloniaTestApplication(typeof(HeadlessApp))]

namespace Beutl.Extensions.Karaoke.Tests;

/// <summary>A headless application with Beutl's styles and default theme, to exercise the views without a display.</summary>
public sealed class HeadlessApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>()
            .UseHarfBuzz()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        var baseUri = new Uri("avares://Beutl.Controls/");
        Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
        {
            Source = new Uri("avares://Beutl.Controls/Styling/Fonts.axaml"),
        });
        // Beutl's default theme, in place of FluentAvalonia's dark colors.
        Resources.ThemeDictionaries[ThemeVariant.Dark] = new ResourceDictionary
        {
            MergedDictionaries = { new ResourceInclude(baseUri) { Source = BeutlDarkBorderTheme.ResourceUri } },
        };
        Styles.Add(new FluentAvaloniaTheme
        {
            CustomAccentColor = BeutlDarkBorderTheme.AccentColor,
            TextVerticalAlignmentOverrideBehavior = TextVerticalAlignmentOverride.Disabled,
        });
        Styles.Add(new StyleInclude(baseUri)
        {
            Source = new Uri("avares://Beutl.Controls/Styles.axaml"),
        });
        // As in Beutl's App.axaml: Enter in a text box moves the focus on.
        Styles.Add(new Style(x => x.OfType<TextBox>())
        {
            Setters = { new Setter(TextBoxAttachment.EnterDownBehaviorProperty, TextBoxAttachment.EnterBehaviorMode.Auto) },
        });
    }
}
