using System.IO;
using System.Text.RegularExpressions;
using System.Windows;

namespace PrismLocal;
public partial class Workspace
{
    bool ReviewProposal(DocumentChange change)
    {
        var dialog = new Window
        {
            Owner = this, Title = "Propuesta de edición · " + Path.GetFileName(active),
            Width = 900, Height = 535, MinWidth = 535, MinHeight = 310,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        Appearance.Apply(dialog);
        dialog.SetResourceReference(BackgroundProperty, "WindowBg");
        dialog.SetResourceReference(ForegroundProperty, "TextFg");
        var panel = new System.Windows.Controls.DockPanel { Margin = new Thickness(16) };
        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var use = new System.Windows.Controls.Button { Content = "Usar propuesta", Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(8) };
        var discard = new System.Windows.Controls.Button { Content = "No usar", IsCancel = true, Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(8) };
        use.Click += (_, _) => dialog.DialogResult = true;
        discard.Click += (_, _) => dialog.DialogResult = false;
        buttons.Children.Add(discard);
        buttons.Children.Add(use);
        System.Windows.Controls.DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom);
        panel.Children.Add(buttons);

        var before = (change.before ?? "").Split('\n');
        var after = (change.after ?? "").Split('\n');
        var common = Math.Min(before.Length, after.Length);
        var first = 0;
        while (first < common && before[first] == after[first]) first++;
        var suffix = 0;
        while (suffix < common - first && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        var line = Math.Max(0, first - 2);
        var compare = new System.Windows.Controls.Grid();
        compare.ColumnDefinitions.Add(new());
        compare.ColumnDefinitions.Add(new());
        void AddColumn(string heading, string[] lines, int column)
        {
            var group = new System.Windows.Controls.GroupBox { Header = $"{heading} · desde línea {line + 1}", Margin = new Thickness(4) };
            group.SetResourceReference(ForegroundProperty, "TextFg");
            var code = new ICSharpCode.AvalonEdit.TextEditor
            {
                Text = string.Join("\n", lines[line..(lines.Length - Math.Max(0, suffix - 2))]),
                IsReadOnly = true, FontSize = 14, WordWrap = true,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                SyntaxHighlighting = Editor.SyntaxHighlighting
            };
            code.SetResourceReference(ForegroundProperty, "TextFg");
            code.SetResourceReference(BackgroundProperty, "ControlBg");
            group.Content = code;
            System.Windows.Controls.Grid.SetColumn(group, column);
            compare.Children.Add(group);
        }
        AddColumn("Código actual", before, 0);
        AddColumn("Código propuesto", after, 1);
        panel.Children.Add(compare);
        dialog.Content = panel;
        Notice("Propuesta preparada. Revisa el cambio y elige Usar propuesta o No usar.");
        return dialog.ShowDialog() == true;
    }
    async void RepairAll(object sender,RoutedEventArgs e)
    {
        if(busy||request!=null||failedMain=="")return;
        await DocumentRequest("Corrige todos los errores de sintaxis LaTeX que impiden compilar. Conserva íntegramente el contenido, títulos, párrafos, datos y estructura. Realiza únicamente correcciones mínimas justificadas por el registro de compilación.",true);
    }

    string DocumentPath(bool repair)
    {
        if(repair)return failedMain.Length > 0 ? failedMain : MainDocumentPath();
        if(active.EndsWith(".tex",StringComparison.OrdinalIgnoreCase))return active;
        return Path.Combine(folder,"main.tex");
    }

    async Task DocumentRequest(string instruction,bool repair)
    {
        repair |= Regex.IsMatch(instruction, @"(?i)^\s*(?:haz que (?:el (?:documento|proyecto) )?compile|arregla (?:todos )?los errores de compilaci[oó]n)\s*[.!]?\s*$");
        if(!SaveAll())return;
        var path=DocumentPath(repair);
        try{ValidateProjectPath(path);if(!File.Exists(path))throw new IOException("Abre el documento LaTeX del proyecto.");}
        catch(Exception ex){Notice(ex.Message);Record(new("info",ex.Message));return;}
        request=new();busy=true;Send.Content="Cancelar";BuildButton.IsEnabled=false;RepairButton.IsEnabled=false;
        var token=request.Token;var started=DateTime.UtcNow;
        var activity=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        activity.Tick+=(_,_)=>{Status.Text=Status.Text.Split(" · Tiempo:")[0]+" · Tiempo: "+(DateTime.UtcNow-started).ToString(@"mm\:ss")+" · Puedes cancelar";};activity.Start();
        try{
            Record(new("user",instruction));Notice("Leyendo el documento…");
            if(repair){await RepairDocument(path,token);return;}
            var previous=File.ReadAllText(path);
            DocumentSlices.Validate(previous);
            var excerpt=DocumentSlices.Select(previous,instruction,Editor.CaretOffset).Text;
            var extra=attachment;attachment="";visualAttachments.Clear();
            if(!repair&&!FastDocumentAssistant.WantsEdit(instruction)){
                var answer=await ai.CompleteAsync([new("system",LocalAssistantPolicy.Text+" Responde brevemente. No afirmes que has editado archivos."),new("user",instruction+"\nDocumento (fragmento):\n"+excerpt+"\nAdjunto local:\n"+extra)],token);
                Record(new("assistant",answer));Notice("Respuesta terminada.");return;
            }
            DocumentChange change;
            var indexChange=LatexIndexEditor.TryPropose(previous,instruction);
            if(indexChange!=null&&!FastDocumentAssistant.IsConclusion(instruction)){change=indexChange;}
            else if(FastDocumentAssistant.IsInsertion(previous,instruction)){
                var baseDocument = indexChange?.after ?? previous;
                var insertion = await FastDocumentAssistant.Propose(ai, baseDocument, instruction + "\nMaterial adjunto local:\n" + extra,
                    false, "", token);
                if (FastDocumentAssistant.InsertAtEnd(instruction) && insertion.before == @"\begin{document}" &&
                    baseDocument.Contains(@"\end{document}", StringComparison.Ordinal))
                {
                    var newContent = insertion.after![insertion.before.Length..].Trim();
                    insertion = insertion with { before = @"\end{document}", after = newContent + "\n\n" + @"\end{document}" };
                }
                change = indexChange == null ? insertion :
                    new("Índice y conclusión en una sola propuesta.", previous, insertion.Apply(baseDocument, false));
            }else{
                var all=Regex.IsMatch(instruction,@"(?i)(todo el (documento|archivo|código)|todas las (líneas|secciones))");
                var slices=all?DocumentSlices.Split(previous):new(){DocumentSlices.Select(previous,instruction,Editor.CaretOffset)};
                var result=new System.Text.StringBuilder();int cursor=0,count=0;
                foreach(var slice in slices){
                    token.ThrowIfCancellationRequested();Notice($"Editando bloque {++count} de {slices.Count} · línea {slice.Line}");
                    var part=await FastDocumentAssistant.Propose(ai,slice.Text,instruction+"\nMaterial adjunto local:\n"+extra,false,"",token,true);
                    result.Append(previous[cursor..slice.Offset]);result.Append(part.after);cursor=slice.Offset+slice.Text.Length;
                }
                result.Append(previous[cursor..]);change=new("Edición por bloques; el resto del archivo se conserva.",previous,result.ToString());
            }
            var updated=change.Apply(previous,false);
            DocumentSlices.Validate(updated);
            if(updated==previous){Record(new("assistant","La propuesta no cambia el documento. Indica qué texto o datos quieres modificar."));Notice("No se propusieron cambios.");return;}
            activity.Stop();Record(new("assistant","Propuesta lista para "+Path.GetRelativePath(folder,path)+". Revisa el código y elige «Usar propuesta» o «No usar»."));
            if(!ReviewProposal(change with { before = previous, after = updated })){Record(new("assistant","Propuesta descartada. El archivo conserva su contenido."));Notice("Propuesta descartada.");return;}
            token.ThrowIfCancellationRequested();
            if(dirty.Contains(path)||File.ReadAllText(path)!=previous)throw new IOException("El documento cambió mientras la IA respondía. Repite la solicitud.");
            var backup=Path.Combine(Meta,"history",Path.GetRelativePath(folder,path));Directory.CreateDirectory(backup);
            File.WriteAllText(Path.Combine(backup,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid()+".bak"),previous);
            Atomic(path,updated);buffers[path]=originals[path]=updated;OpenText(path);
            var offset = 0;
            while (offset < Math.Min(previous.Length, updated.Length) && previous[offset] == updated[offset]) offset++;
            Editor.CaretOffset = offset;
            Editor.ScrollToLine(Editor.Document.GetLineByOffset(offset).LineNumber);
            Record(new("assistant","Cambio guardado en "+Path.GetRelativePath(folder,path)+". Pulsa Compilar para actualizar el PDF."));
            Notice("Código guardado. PDF pendiente de compilación.");
        }catch(OperationCanceledException) when(token.IsCancellationRequested){Notice("Solicitud cancelada.");Record(new("info","Solicitud cancelada."));}
        catch(Exception ex){Notice(ex.Message);Record(new("info",ex.Message));}
        finally{activity.Stop();request.Dispose();request=null;busy=false;Send.Content="↑";BuildButton.IsEnabled=true;RepairButton.IsEnabled=true;}
    }
}
