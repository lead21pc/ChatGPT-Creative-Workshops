using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using RevampNext.Core;

namespace RevampNext.App;

public sealed class SettingsWindow : Window
{
    private readonly IssueCoordinator _coordinator;
    private readonly Action _saved;
    private readonly TextBox _model, _target, _timeout, _output, _context, _workspace;
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly ComboBox _provider;
    private readonly Dictionary<string, string> _credentialTargets;
    private bool _ownerClosing;

    public SettingsWindow(IssueCoordinator coordinator, AppConfig config, Action saved)
    {
        _coordinator = coordinator;
        _saved = saved;
        _credentialTargets = new(config.ProviderCredentialTargets ?? new(), StringComparer.Ordinal);
        _provider = new ComboBox { Name = "ProviderBox", IsEditable = false };
        _provider.Items.Add("openai"); // Only installed production provider in Phase 1.
        if (config.ProviderId == "openai") _provider.SelectedItem = "openai";
        Title = "Cài đặt Revamp Next";
        Width = Math.Min(620, SystemParameters.WorkArea.Width);
        Height = Math.Min(720, SystemParameters.WorkArea.Height);
        FontSize = 16;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        NameScope.SetNameScope(this, new NameScope());
        var panel = new StackPanel { Margin = new Thickness(24) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = "Provider", Margin = new Thickness(0, 12, 0, 4) });
        RegisterName("ProviderBox", _provider);
        panel.Children.Add(_provider);
        _model = Editor("Model cho lần gọi tiếp", "ModelIdBox", config.ConfiguredModelId);
        _workspace = Editor("Thư mục làm việc", "WorkspaceRootBox", config.WorkspaceRoot ?? "");
        var chooseFolder = new Button { Content = "Chọn thư mục" };
        chooseFolder.Click += (_, _) => { var picker = new Microsoft.Win32.OpenFolderDialog(); if (picker.ShowDialog(this) == true) _workspace.Text = picker.FolderName; };
        panel.Children.Add(chooseFolder);
        panel.Children.Add(new TextBlock { Text = "Trạng thái credential của provider đang chọn", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 0) });
        panel.Children.Add(_message);
        var primary = panel;
        panel = new StackPanel();
        primary.Children.Add(new Expander { Header = "Nâng cao", Content = panel, Margin = new Thickness(0, 16, 0, 0) });
        _target = Editor("Tên mục khóa API (không phải khóa API)", "CredentialTargetBox", config.CredentialTargetName);
        _timeout = Editor("Thời gian chờ (giây)", "TimeoutBox", config.TimeoutSeconds.ToString());
        _output = Editor("Giới hạn đầu ra (token)", "MaxOutputBox", config.MaxOutputTokens.ToString());
        _context = Editor("Giới hạn đầu vào (ký tự)", "MaxContextBox", config.MaxContextChars.ToString());
        panel = primary;
        var actions = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
        panel.Children.Add(actions);
        AddButton("Lưu cấu hình", "SaveConfigButton", (_, _) => Save());
        AddButton("Kiểm tra credential", "RecheckCredButton", (_, _) => CheckCredential(CurrentCredentialConfig()));
        AddButton("Đóng", "CloseSettingsButton", (_, _) => Close(), true);
        panel.Children.Add(new TextBlock { Text = "API key chỉ đọc từ Windows Credential Manager. Đọc được credential không có nghĩa provider đã chấp nhận key.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
        _provider.SelectionChanged += (_, _) =>
        {
            _model.Clear();
            var provider = _provider.SelectedItem as string ?? string.Empty;
            _target.Text = _credentialTargets.GetValueOrDefault(provider, $"RevampNext:{provider}");
            CheckCredential(CurrentCredentialConfig());
        };
        CheckCredential(CurrentCredentialConfig());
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

    private AppConfig CurrentCredentialConfig() => new()
    {
        ProviderId = _provider.SelectedItem as string ?? string.Empty,
        CredentialTargetName = _target.Text.Trim(),
        ProviderCredentialTargets = new(_credentialTargets, StringComparer.Ordinal)
    };

    private void CheckCredential(AppConfig config)
    {
        var status = _coordinator.GetCredentialStatus(config);
        _message.Text = status.IsReadableFromStore ? "Khóa API đã lưu: đọc được (không xác nhận provider chấp nhận)." : "Khóa API đã lưu: không đọc được.";
    }
    private void Save()
    {
        if (_provider.SelectedItem is not string || string.IsNullOrWhiteSpace(_model.Text) || string.IsNullOrWhiteSpace(_target.Text)
            || !int.TryParse(_timeout.Text, out var timeout) || timeout <= 0
            || !int.TryParse(_output.Text, out var output) || output <= 0
            || !int.TryParse(_context.Text, out var context) || context <= 0)
        {
            _message.Text = "Model và tên mục khóa API phải có giá trị; các giới hạn phải là số nguyên dương.";
            return;
        }
        try
        {
            _coordinator.SaveConfig(new AppConfig { ProviderId = (string)_provider.SelectedItem, ProviderCredentialTargets = new(_credentialTargets), ConfiguredModelId = _model.Text.Trim(),
                WorkspaceRoot = string.IsNullOrWhiteSpace(_workspace.Text) ? null : SourceResolver.Normalize(_workspace.Text),
                CredentialTargetName = _target.Text.Trim(), TimeoutSeconds = timeout, MaxOutputTokens = output, MaxContextChars = context });
            _saved();
            _message.Text = "Đã lưu cấu hình. Có hiệu lực cho lần gọi tiếp theo.";
        }
        catch (Exception ex) { _message.Text = "Chưa lưu cấu hình: " + SecretSanitizer.Sanitize(ex.Message).SanitizedText; }
    }
}
