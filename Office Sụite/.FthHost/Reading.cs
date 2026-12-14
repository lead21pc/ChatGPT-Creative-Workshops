using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using System.Text.RegularExpressions;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

record Heading(string Title,int Line);
record ChangeRow(string Sign,string Text)
{
    public static ChangeRow[] Build(string before,string after,int first)
    {
        int left=first,right=first;
        var rows=new List<ChangeRow>();
        foreach(var line in InlineDiffBuilder.Diff(before,after,false,false).Lines)
        {
            var sign=line.Type switch {ChangeType.Inserted=>"+",ChangeType.Deleted=>"-",_=>" "};
            string a=sign=="+"?"":(left++).ToString(),b=sign=="-"?"":(right++).ToString();
            rows.Add(new(sign,$"{a,4} {b,4} {sign} {line.Text}"));
        }
        return rows.ToArray();
    }
}

static class Reading
{
    static string Title(ContainerInline? inline)=>inline==null?"":string.Concat(inline.Select(i=>i switch {
        LiteralInline t=>t.Content.ToString(),CodeInline c=>c.Content,ContainerInline nested=>Title(nested),_=>""
    }));
    public static Heading[] Outline(string text)=>Markdown.Parse(text).Descendants<HeadingBlock>()
        .Select(h=>new Heading(new string(' ',(h.Level-1)*2)+Title(h.Inline),h.Line+1)).ToArray();

    public static FlowDocument Render(string text,Brush ink,Brush accent,Brush shade,double size)
    {
        var doc=new FlowDocument {PagePadding=new Thickness(6),FontFamily=new FontFamily("Segoe UI"),FontSize=size,Foreground=ink};
        void InlineText(InlineCollection target,ContainerInline? nodes)
        {
            if(nodes==null) return;
            foreach(var node in nodes)
            {
                switch(node)
                {
                    case CodeInline code:target.Add(new Run(code.Content){Background=shade,FontFamily=new FontFamily("Consolas")});break;
                    case LiteralInline literal:target.Add(new Run(literal.Content.ToString()));break;
                    case LineBreakInline:target.Add(new LineBreak());break;
                    case ContainerInline nest:
                        Span span=nest switch {EmphasisInline {DelimiterCount:1}=>new Italic(),EmphasisInline=>new Bold(),
                            LinkInline=>new Underline{Foreground=accent},_=>new Span()};
                        InlineText(span.Inlines,nest);target.Add(span);break;
                    default:target.Add(new Run(node.ToString()));break;
                }
            }
        }
        void AddBlocks(ContainerBlock parent,int depth=0,bool quote=false,string marker="")
        {
            foreach(var block in parent)
            {
                if(block is ListBlock list)
                {
                    int index=1;
                    foreach(var item in list.OfType<ListItemBlock>()) AddBlocks(item,depth+1,quote,list.IsOrdered?$"{index++}.  ":"•  ");
                    continue;
                }
                if(block is ContainerBlock group){AddBlocks(group,depth+1,quote||block is QuoteBlock,marker);continue;}
                var p=new Paragraph{Margin=new Thickness(depth*12,4,0,6)};
                if(quote){p.BorderThickness=new Thickness(3,0,0,0);p.BorderBrush=accent;p.Padding=new Thickness(8,0,0,0);}
                if(marker!=""){p.Inlines.Add(new Run(marker));marker="";}
                if(block is HeadingBlock h){p.FontSize=size+Math.Max(1,12-h.Level*2);p.FontWeight=FontWeights.SemiBold;p.Foreground=accent;}
                if(block is CodeBlock code){
                    p.FontFamily=new FontFamily("Consolas");p.Background=shade;p.Padding=new Thickness(6);
                    p.Inlines.Add(new Run(code.Lines.ToString()));
                }
                else if(block is ThematicBreakBlock) p.Inlines.Add(new Run("────────────"));
                else if(block is LeafBlock leaf) InlineText(p.Inlines,leaf.Inline);
                doc.Blocks.Add(p);
            }
        }
        AddBlocks(Markdown.Parse(text));
        return doc;
    }
}
sealed class MarkdownColors(Brush accent,Brush code):DocumentColorizingTransformer
{
    static readonly Regex Marks=new(@"^ {0,3}(?:#{1,6}\s.*|>.*|[-*+]\s|\d+\.\s|[-*_]{3,}\s*$)|\*\*[^*]+\*\*|\*[^*]+\*|_[^_]+_|" + "\x60+[^\x60]*\x60+|^\x60{3}.*" + @"|\[[^\]]+\]\([^)]+\)",RegexOptions.NonBacktracking);
    protected override void ColorizeLine(ICSharpCode.AvalonEdit.Document.DocumentLine line)
    {
        foreach(Match m in Marks.Matches(CurrentContext.Document.GetText(line)))
            ChangeLinePart(line.Offset+m.Index,line.Offset+m.Index+m.Length,part=>{
                var props=part.TextRunProperties;
                props.SetForegroundBrush(m.Value[0]=='\x60'?code:accent);
                var t=props.Typeface;
                bool italic=m.Value.StartsWith('_') || (m.Value.StartsWith('*')&&!m.Value.StartsWith("**"));
                props.SetTypeface(new Typeface(t.FontFamily,italic?FontStyles.Italic:t.Style,italic?t.Weight:FontWeights.SemiBold,t.Stretch));
            });
    }
}
