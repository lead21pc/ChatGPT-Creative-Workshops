using System.Windows;
using RevampNext.Core;

namespace RevampNext.App;

public partial class App : Application
{
    private OpenAiResponsesAdapter? _adapter;
    private IssueCoordinator? _coordinator;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string? dataRoot = null;
        for (var i = 0; i < e.Args.Length - 1; i++)
        {
            if (string.Equals(e.Args[i], "--data-root", StringComparison.OrdinalIgnoreCase))
            {
                dataRoot = e.Args[i + 1];
                break;
            }
        }

        var store = new IssueStore(dataRoot);
        var packageLoader = new SemanticPackageLoader();
        var credentialStore = new WindowsCredentialManagerStore();
        _adapter = new OpenAiResponsesAdapter(credentialStore);
        _coordinator = new IssueCoordinator(store, packageLoader, credentialStore,
            providerId => providerId == _adapter.ProviderId ? _adapter : null);

        var conversations = new ConversationStore(store.DataRoot);
        var session = new WorkbenchSession(store.DataRoot, preferences => new ConversationCoordinator(
            conversations, packageLoader, _adapter,
            string.IsNullOrWhiteSpace(preferences.CodexPath) ? null : new CodexReadOnlyInspectionClient(preferences.CodexPath),
            string.IsNullOrWhiteSpace(preferences.CodexPath) ? null : new CodexExecutionClient(preferences.CodexPath)));
        var window = new WorkbenchWindow(session, _coordinator, store.DataRoot);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _coordinator?.Dispose();
        _adapter?.Dispose();
        base.OnExit(e);
    }
}
