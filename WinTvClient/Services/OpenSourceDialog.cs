using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace WinTvClient.Services;

/// <summary>
/// Dark-themed dialog that lets the user pick a playlist source:
/// either a remote URL or a local file. Returns null on cancel.
/// </summary>
public sealed class OpenSourceDialog : Window
{
    readonly TextBox _txt;
    public string? Source { get; private set; }

    public OpenSourceDialog(string? current = null)
    {
        Title           = "Open playlist";
        Width           = 480;
        SizeToContent   = SizeToContent.Height;
        ResizeMode      = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background      = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
        Foreground      = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));

        var outer = new StackPanel { Margin = new Thickness(16) };

        outer.Children.Add(new TextBlock
        {
            Text       = "URL or file path",
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize   = 11,
            Margin     = new Thickness(0, 0, 0, 4),
        });

        _txt = new TextBox
        {
            Text            = current ?? "",
            Background      = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)),
            Foreground      = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
            BorderBrush     = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A)),
            BorderThickness = new Thickness(1),
            Padding         = new Thickness(8, 6, 8, 6),
            FontFamily      = new FontFamily("Segoe UI"),
            FontSize        = 12,
            CaretBrush      = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
            AcceptsReturn   = false,
        };
        outer.Children.Add(_txt);

        // Browse button row
        var browseRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 6, 0, 16),
        };
        var browseBtn = MakeButton("Browse file…", false);
        browseBtn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title  = "Select playlist file",
                Filter = "Playlist files (*.m3u;*.m3u8)|*.m3u;*.m3u8|All files (*.*)|*.*",
            };
            if (dlg.ShowDialog(this) == true)
                _txt.Text = dlg.FileName;
        };
        browseRow.Children.Add(browseBtn);
        outer.Children.Add(browseRow);

        // OK / Cancel
        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var ok     = MakeButton("Open", true);
        var cancel = MakeButton("Cancel", false);
        ok.Click     += (_, _) => Confirm();
        cancel.Click += (_, _) => DialogResult = false;
        btnRow.Children.Add(cancel);
        btnRow.Children.Add(ok);
        outer.Children.Add(btnRow);

        Content = outer;

        // Enter confirms, Escape cancels
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)  { Confirm(); e.Handled = true; }
            if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        };

        Loaded += (_, _) =>
        {
            _txt.Focus();
            _txt.SelectAll();
        };
    }

    void Confirm()
    {
        var val = _txt.Text.Trim();
        if (string.IsNullOrEmpty(val)) return;
        Source       = val;
        DialogResult = true;
    }

    static Button MakeButton(string label, bool isPrimary)
    {
        var btn = new Button
        {
            Content         = label,
            Padding         = new Thickness(16, 6, 16, 6),
            Margin          = new Thickness(6, 0, 0, 0),
            Cursor          = Cursors.Hand,
            FontFamily      = new FontFamily("Segoe UI"),
            FontSize        = 12,
            BorderThickness = new Thickness(0),
            Background      = isPrimary
                ? new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0))
                : new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A)),
            Foreground      = new SolidColorBrush(Colors.White),
        };
        return btn;
    }
}
