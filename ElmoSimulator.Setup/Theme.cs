using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ElmoSimulator.Setup;

/// <summary>
/// The wizard's visual theme as code. The WPF default Button/ListBoxItem templates ignore
/// Background/Foreground, which is why the first build showed white buttons with washed-out text;
/// these templates own every visual state explicitly.
/// </summary>
internal static class Theme
{
    public static readonly Brush Bg = Brush("#0F1216");
    public static readonly Brush Panel = Brush("#161B22");
    public static readonly Brush FieldBg = Brush("#121820");
    public static readonly Brush Fg = Brush("#E6E6E6");
    public static readonly Brush Muted = Brush("#8B949E");
    public static readonly Brush Accent = Brush("#D8A24A");
    public static readonly Brush AccentHover = Brush("#E8B45F");
    public static readonly Brush AccentPressed = Brush("#C08F3C");
    public static readonly Brush BorderColor = Brush("#39424E");
    public static readonly Brush Hover = Brush("#232C38");
    public static readonly Brush Pressed = Brush("#2B3644");
    public static readonly Brush Selected = Brush("#2E3A48");
    public static readonly Brush OnAccent = Brush("#14171C");
    public static readonly Brush Ok = Brush("#3FB950");
    public static readonly Brush Bad = Brush("#F85149");

    public static readonly Style ButtonStyle = BuildButton(false);
    public static readonly Style PrimaryButtonStyle = BuildButton(true);

    public static readonly Style FieldStyle = BuildField();
    public static readonly Style PasswordFieldStyle = BuildPasswordField();
    public static readonly Style ListItemStyle = BuildListItem();

    private static Brush Brush(string hex) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!) { };

    private static ControlTemplate ButtonTemplate(bool primary)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, primary ? AccentHover : Hover));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Control.BackgroundProperty, primary ? AccentPressed : Pressed));
        template.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Control.BackgroundProperty, Panel));
        disabled.Setters.Add(new Setter(Control.ForegroundProperty, Muted));
        disabled.Setters.Add(new Setter(Control.BorderBrushProperty, BorderColor));
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.6));
        template.Triggers.Add(disabled);

        return template;
    }

    private static Style BuildButton(bool primary)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, primary ? Accent : Panel));
        style.Setters.Add(new Setter(Control.ForegroundProperty, primary ? OnAccent : Fg));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, primary ? Accent : BorderColor));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(18, 8, 18, 8)));
        style.Setters.Add(new Setter(Control.FontWeightProperty, primary ? FontWeights.SemiBold : FontWeights.Normal));
        style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
        // Template references trigger setters by property only; the primary flag is resolved in the factory.
        style.Setters.Add(new Setter(Control.TemplateProperty, ButtonTemplate(primary)));

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        style.Triggers.Add(disabled);
        return style;
    }

    private static Style BuildField() => BuildFieldStyle(typeof(TextBox));

    private static Style BuildPasswordField() => BuildFieldStyle(typeof(PasswordBox));

    private static Style BuildFieldStyle(Type controlType)
    {
        var style = new Style(controlType);
        style.Setters.Add(new Setter(Control.BackgroundProperty, FieldBg));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Fg));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, BorderColor));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        if (controlType == typeof(TextBox))
            style.Setters.Add(new Setter(TextBox.CaretBrushProperty, Fg));
        return style;
    }

    private static Style BuildListItem()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new Thickness(10, 7, 10, 7));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        border.AppendChild(content);

        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border };

        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, Selected));
        template.Triggers.Add(selected);

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, Hover));
        template.Triggers.Add(hover);

        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Fg));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 0, 2)));
        return style;
    }
}
