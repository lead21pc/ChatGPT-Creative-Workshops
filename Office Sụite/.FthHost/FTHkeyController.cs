using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

sealed class FTHkeyController
{
    readonly TextEditor editor;
    TextDocument? document;
    string composition = "", raw = "";
    int start;
    bool literal, applying, attached;

    public FTHkeyController(TextEditor editor)
    {
        this.editor = editor;
        editor.Options.EnableImeSupport = false;
        InputMethod.SetIsInputMethodEnabled(editor.TextArea, false);
        editor.Loaded += Loaded;
        editor.Unloaded += Unloaded;
        if (editor.IsLoaded) Attach();
    }
    void Loaded(object s, RoutedEventArgs e) => Attach();
    void Unloaded(object s, RoutedEventArgs e) => Detach();
    void Attach()
    {
        if (attached) return;
        attached = true;
        editor.TextArea.TextEntering += Entering;
        editor.TextArea.Caret.PositionChanged += PositionChanged;
        editor.TextArea.SelectionChanged += PositionChanged;
        editor.TextArea.PreviewKeyDown += KeyDown;
        editor.TextArea.PreviewMouseDown += MouseDown;
        editor.TextArea.LostKeyboardFocus += LostFocus;
        editor.DocumentChanged += DocumentChanged;
        DataObject.AddPastingHandler(editor.TextArea, Pasting);
        BindDocument();
    }
    void Detach()
    {
        if (!attached) return;
        attached = false;
        editor.TextArea.TextEntering -= Entering;
        editor.TextArea.Caret.PositionChanged -= PositionChanged;
        editor.TextArea.SelectionChanged -= PositionChanged;
        editor.TextArea.PreviewKeyDown -= KeyDown;
        editor.TextArea.PreviewMouseDown -= MouseDown;
        editor.TextArea.LostKeyboardFocus -= LostFocus;
        editor.DocumentChanged -= DocumentChanged;
        DataObject.RemovePastingHandler(editor.TextArea, Pasting);
        if (document != null) document.Changed -= Changed;
        document = null;
        Reset();
    }
    void BindDocument()
    {
        if (document != null) document.Changed -= Changed;
        document = editor.Document;
        if (document != null) document.Changed += Changed;
        Reset();
    }
    public void Reset() { composition = ""; raw = ""; literal = false; }
    void DocumentChanged(object? s, EventArgs e) => BindDocument();
    void Changed(object? s, DocumentChangeEventArgs e) { if (!applying) Reset(); }
    void PositionChanged(object? s, EventArgs e) { if (!applying) Reset(); }
    void LostFocus(object s, KeyboardFocusChangedEventArgs e) => Reset();
    void MouseDown(object s, MouseButtonEventArgs e) => Reset();
    void Pasting(object s, DataObjectPastingEventArgs e) => Reset();
    void KeyDown(object s, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0 ||
            e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Escape or Key.Back or Key.Delete or Key.Enter or Key.Tab)
            Reset();
    }
    void Entering(object s, TextCompositionEventArgs e)
    {
        if (e.Handled || editor.IsReadOnly || !editor.TextArea.IsKeyboardFocused || document == null ||
            e.Text.Length != 1 || !char.IsAsciiLetter(e.Text[0]) ||
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0 ||
            editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection || editor.TextArea.OverstrikeMode) {
            Reset(); return;
        }
        int caret = editor.CaretOffset;
        int removal = composition.Length;
        if (!editor.TextArea.Selection.IsEmpty) {
            Reset();start = editor.SelectionStart;removal = editor.SelectionLength;
        }
        else if (composition.Length == 0 || caret != start + composition.Length || start < 0 ||
            start + composition.Length > document.TextLength || document.GetText(start, composition.Length) != composition) {
            Reset(); start = caret;removal = 0;
        }
        var proposal = SimpleTelexComposer.Append(composition, raw, e.Text[0], literal);
        var boundary = editor.TextArea.ReadOnlySectionProvider;
        var range = new TextSegment { StartOffset = start, Length = removal };
        var deletable = boundary.GetDeletableSegments(range).ToArray();
        if (!boundary.CanInsert(start) || (range.Length > 0 &&
            (deletable.Length != 1 || deletable[0].Offset != start || deletable[0].Length != range.Length))) {
            Reset(); e.Handled = true; return;
        }
        e.Handled = true;
        applying = true;
        try {
            using (document.RunUpdate()) {
                document.Replace(start, removal, proposal.Text);
                editor.CaretOffset = start + proposal.Text.Length;
                editor.TextArea.ClearSelection();
            }
            composition = proposal.Text;
            raw = proposal.Raw;
            literal = proposal.Literal;
        }
        finally { applying = false; }
    }
}
