using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using RevampNext.Core;

namespace RevampNext.App;

public sealed class SettingsWindow : Window
{
    private readonly IssueCoordinator _coordinator;
    private readonly Action _saved;
    private readonly TextBox _model, _target, _timeout, _output, _context;
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly string _provider;
    private bool _ownerClosing;

    public SettingsWindow(IssueCoordinator coordinator, AppConfig config, Action saved)
    {
        _coordinator = coordinator;
        _saved = saved;
        _provider = config.ProviderId;
        Title = "Cài đặt Revamp Next";
        Width = Math.Min(620, SystemParameters.WorkArea.Width);
        Height = Math.Min(720, SystemParameters.WorkArea.Height);
        FontSize = 16;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        NameScope.SetNameScope(this, new NameScope());
        var panel = new StackPanel { Margin = new Thickness(24) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = $"Provider: {_provider}", FontWeight = FontWeights.Bold });
        _model = Editor("Model cho lần gọi tiếp", "ModelIdBox", config.ConfiguredModelId);
        _target = Editor("Credential target (không phải API key)", "CredentialTargetBox", config.CredentialTargetName);
        _timeout = Editor("Thời gian chờ (giây)", "TimeoutBox", config.TimeoutSeconds.ToString());
        _output = Editor("Giới hạn output (token)", "MaxOutputBox", config.MaxOutputTokens.ToString());
        _context = Editor("Giới hạn ngữ cảnh (ký tự)", "MaxContextBox", config.MaxContextChars.ToString());
        var actions = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
        panel.Children.Add(actions);
        AddButton("Lưu cấu hình", "SaveConfigButton", (_, _) => Save());
        AddButton("Kiểm tra credential", "RecheckCredButton", (_, _) => CheckCredential(_coordinator.LoadConfig()));
        AddButton("Đóng", "CloseSettingsButton", (_, _) => Close(), true);
        panel.Children.Add(_message);
        panel.Children.Add(new TextBlock { Text = "API key chỉ đọc từ Windows Credential Manager. Đọc được credential không có nghĩa provider đã chấp nhận key.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
        CheckCredential(config);
        var subscribed = false;
        Loaded += (_, _) => { if (!subscribed && Owner is not null) { Owner.Closing += OwnerClosing; subscribed = true; } };
        Closing += (_, e) => { if (!_ownerClosing) { e.Cancel = true; Hide(); } };

        TextBox Editor(string label, string name, string value)
        {
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 12, 0, 4) });
            var box = new TextBox { Name = name, Text = value, Padding = new Thickness(6) };
            RegisterName(name, box);
            panel.Children.Add(box);
            return box;
        }
        void AddButton(string text, string name, RoutedEventHandler handler, bool cancel = false)
        {
            var button = new Button { Name = name, Content = text, IsCancel = cancel, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 6, 6) };
            button.Click += handler;
            RegisterName(name, button);
            actions.Children.Add(button);
        }
    }
    private void OwnerClosing(object? sender, CancelEventArgs e) => _ownerClosing = true;

    private void CheckCredential(AppConfig config)
    {
        var status = _coordinator.GetCredentialStatus(config);
        _message.Text = status.IsReadableFromStore ? "Credential đã lưu: đọc được (không xác nhận provider chấp nhận)." : "Credential đã lưu: không đọc được.";
    }
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_model.Text) || string.IsNullOrWhiteSpace(_target.Text)
            || !int.TryParse(_timeout.Text, out var timeout) || timeout <= 0
            || !int.TryParse(_output.Text, out var output) || output <= 0
            || !int.TryParse(_context.Text, out var context) || context <= 0)
        {
            _message.Text = "Model và credential target phải có giá trị; các giới hạn phải là số nguyên dương.";
            return;
        }
        try
        {
            _coordinator.SaveConfig(new AppConfig { ProviderId = _provider, ConfiguredModelId = _model.Text.Trim(),
                CredentialTargetName = _target.Text.Trim(), TimeoutSeconds = timeout, MaxOutputTokens = output, MaxContextChars = context });
            _saved();
            _message.Text = "Đã lưu cấu hình. Có hiệu lực cho lần gọi tiếp theo.";
        }
        catch (Exception ex) { _message.Text = "Chưa lưu cấu hình: " + SecretSanitizer.Sanitize(ex.Message).SanitizedText; }
    }
}
