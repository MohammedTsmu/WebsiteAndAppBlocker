using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Locker.Core;

namespace Locker.App;

/// <summary>Small question window: enter, create, or recover the password.</summary>
sealed class PasswordDialog : Window
{
    readonly StackPanel body = new() { Margin = new(28, 22, 28, 24) };

    PasswordDialog(Window? owner, string title)
    {
        if (owner is not null) Owner = owner;
        (Title, Width, SizeToContent, ResizeMode) = ( Texts.Get("app"), 460, SizeToContent.Height, ResizeMode.NoResize);
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        ShowInTaskbar = owner is null;
        (FontFamily, FontSize, FlowDirection) = ((FontFamily)FindResource("Body"), 15, Texts.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
        (Background, Foreground) = ((Brush)FindResource("Floor"), (Brush)FindResource("Ink"));
        Content = body;
        body.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Title"), FontSize = 26 });
    }

    Button AddButton(string key, bool primary, Action click)
    {
        var b = new Button { Content = Texts.Get(key), Style = (Style)FindResource(primary ? "Primary" : "Quiet"), IsDefault = primary, IsCancel = key == "dlg_cancel", Margin = new(0, 10, 0, 0) };
        b.Click += (_, _) => click();
        body.Children.Add(b);
        return b;
    }

    void Note(string text) => body.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Para"), Margin = new(0, 2, 0, 12) });

    T Field<T>(string label) where T : Control, new()
    {
        body.Children.Add(new Label { Content = Texts.Get(label), Padding = new(0, 4, 0, 4), FontWeight = FontWeights.SemiBold });
        var f = new T { Style = (Style)FindResource("Field"), FlowDirection = FlowDirection.LeftToRight };
        System.Windows.Automation.AutomationProperties.SetName(f, Texts.Get(label));
        body.Children.Add(f);
        return f;
    }

    public static string? Ask(Window owner, AppModel model, string? why)
    {
        string? result = null;
        var forgot = false;
        var d = new PasswordDialog(owner, Texts.Get("dlg_pw"));
        if (why is not null) d.Note(why);
        var box = d.Field<PasswordBox>("pw_title");
        d.AddButton("dlg_ok", true, () => { result = box.Password; d.DialogResult = true; });
        d.AddButton("dlg_forgot", false, () => { forgot = true; d.DialogResult = false; });
        d.AddButton("dlg_cancel", false, () => d.DialogResult = false);
        d.Loaded += (_, _) => box.Focus();
        d.ShowDialog();
        return forgot ? Recover(owner, model) : string.IsNullOrEmpty(result) ? null : result;
    }

    public static string? AskNew(Window? owner)
    {
        string? result = null;
        var d = new PasswordDialog(owner, Texts.Get("dlg_new"));
        d.Note(Texts.Get("dlg_new_hint"));
        var box = d.Field<PasswordBox>("dlg_new");
        d.AddButton("dlg_ok", true, () => { if (box.Password.Length < 4) return; result = box.Password; d.DialogResult = true; });
        d.AddButton("dlg_cancel", false, () => d.DialogResult = false);
        d.Loaded += (_, _) => box.Focus();
        return d.ShowDialog() == true ? result : null;
    }

    static string? Recover(Window owner, AppModel model)
    {
        string? result = null, next = null;
        var d = new PasswordDialog(owner, Texts.Get("dlg_forgot"));
        var code = d.Field<TextBox>("dlg_code");
        var box = d.Field<PasswordBox>("dlg_new");
        var note = new TextBlock { Style = (Style)d.FindResource("Para"), FontWeight = FontWeights.SemiBold, Margin = new(0, 8, 0, 0) };
        d.body.Children.Add(note);
        d.AddButton("dlg_ok", true, async () =>
        {
            var typed = box.Password;
            var r = await model.Run(new("password-reset", typed, Items: [code.Text]), quiet: true);
            if (!r.Ok) { note.Text = Texts.Error(r.Error); return; }
            (result, next) = (typed, r.Text);
            d.DialogResult = true;
        });
        d.AddButton("dlg_cancel", false, () => d.DialogResult = false);
        d.Loaded += (_, _) => code.Focus();
        d.ShowDialog();
        if (next is not null) ShowCode(owner, next);
        return result;
    }

    public static void ShowCode(Window? owner, string code)
    {
        var d = new PasswordDialog(owner, Texts.Get("dlg_code"));
        d.Note(Texts.Get("dlg_code_save"));
        d.body.Children.Add(new TextBox { Text = code, IsReadOnly = true, Style = (Style)d.FindResource("Field"), FlowDirection = FlowDirection.LeftToRight, FontWeight = FontWeights.Bold, FontSize = 19, TextAlignment = TextAlignment.Center });
        d.AddButton("dlg_copy", false, () => { try { Clipboard.SetText(code); } catch (System.Runtime.InteropServices.ExternalException) { } });
        d.AddButton("dlg_done", true, () => d.DialogResult = true);
        d.ShowDialog();
    }
}
