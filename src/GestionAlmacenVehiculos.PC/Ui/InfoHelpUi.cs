using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GestionAlmacenVehiculos.PC.Localization;

namespace GestionAlmacenVehiculos.PC.Ui;

/// <summary>Botón (i) + diálogo de ayuda, mismo espíritu que Logi Compass OfficeUi.</summary>
internal static class InfoHelpUi
{
    private static readonly HashSet<FrameworkElement> Attached = [];
    private static StackPanel? _titleHelpRow;

    public static Button CreateButton(string helpKey, Window? owner = null)
    {
        var button = new Button
        {
            Content = "i",
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Ayuda",
            Tag = helpKey,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0xE8, 0xE2, 0xD6)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x5E, 0x59)),
            BorderThickness = new Thickness(0),
        };
        button.Template = BuildRoundTemplate();
        button.Click += (_, _) =>
        {
            var key = button.Tag as string ?? helpKey;
            var w = owner ?? Window.GetWindow(button);
            if (w is not null)
                ShowHelp(w, key);
        };
        return button;
    }

    public static void AttachBeside(TextBlock label, string helpKey, Window? owner = null)
    {
        if (!Attached.Add(label))
            return;
        if (label.Parent is not Panel parent)
            return;

        var index = parent.Children.IndexOf(label);
        if (index < 0)
            return;

        parent.Children.RemoveAt(index);
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(label);
        row.Children.Add(CreateButton(helpKey, owner));
        parent.Children.Insert(index, row);
    }

    public static void AttachAfter(FrameworkElement element, string helpKey, Window? owner = null)
    {
        if (!Attached.Add(element))
            return;
        if (element.Parent is not Panel parent)
            return;
        var index = parent.Children.IndexOf(element);
        if (index < 0)
            return;
        parent.Children.Insert(index + 1, CreateButton(helpKey, owner));
    }

    public static void AttachToTitle(TextBlock title, string helpKey, Window owner)
    {
        if (_titleHelpRow is not null)
        {
            SetTitleHelpKey(helpKey);
            return;
        }

        if (title.Parent is not DockPanel dock)
        {
            AttachBeside(title, helpKey, owner);
            return;
        }

        dock.Children.Remove(title);
        _titleHelpRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _titleHelpRow.Children.Add(title);
        _titleHelpRow.Children.Add(CreateButton(helpKey, owner));
        DockPanel.SetDock(_titleHelpRow, Dock.Left);
        dock.Children.Insert(0, _titleHelpRow);
    }

    public static void SetTitleHelpKey(string helpKey)
    {
        if (_titleHelpRow is null)
            return;
        foreach (var child in _titleHelpRow.Children)
        {
            if (child is Button { Content: "i" } b)
            {
                b.Tag = helpKey;
                return;
            }
        }
    }

    public static void ShowHelp(Window owner, string helpKey)
    {
        var (title, body) = HelpTexts.Get(helpKey);
        var close = new Button
        {
            Content = "Cerrar",
            MinWidth = 96,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap,
        });
        root.Children.Add(new TextBlock
        {
            Text = body,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 400,
            LineHeight = 20,
        });
        root.Children.Add(close);
        var dialog = new Window
        {
            Title = "Ayuda",
            Content = root,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
        };
        close.Click += (_, _) => dialog.Close();
        dialog.ShowDialog();
    }

    private static ControlTemplate BuildRoundTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        return template;
    }
}
