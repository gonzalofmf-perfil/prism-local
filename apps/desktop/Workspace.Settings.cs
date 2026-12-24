using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace PrismLocal;
public partial class Workspace
{
    void ModelSettings()
    {
        if(request!=null||busy)return;
        var current=File.ReadAllText(ai.SettingsPath);
        var dialog=new Window{Owner=this,Title="Modelo local · Ajustes",Width=680,Height=440,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new System.Windows.Controls.DockPanel{Margin=new Thickness(16)};
        var save=new System.Windows.Controls.Button{Content="Guardar",Padding=new Thickness(12,6,12,6)};
        System.Windows.Controls.DockPanel.SetDock(save,System.Windows.Controls.Dock.Bottom);
        panel.Children.Add(save);
        var editor=new System.Windows.Controls.TextBox{Text=current,AcceptsReturn=true,FontFamily=new System.Windows.Media.FontFamily("Consolas"),VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
        panel.Children.Add(editor);dialog.Content=panel;
        save.Click+=(_,_)=>{
            try{
                var config=JsonSerializer.Deserialize<InferenceSettings>(editor.Text)??throw new IOException("Configuración vacía.");
                if(config.Port<1024||config.Port>65535||config.ContextSize<512||config.MaxTokens<1||config.MaxTokens>=config.ContextSize)throw new IOException("Revisa el puerto y los límites de contexto.");
                ai.Stop();Atomic(ai.SettingsPath,JsonSerializer.Serialize(config,new JsonSerializerOptions{WriteIndented=true}));dialog.DialogResult=true;
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message);}
        };
        dialog.ShowDialog();
    }
    void RestoreBackup()
    {
        if(active==""||request!=null||busy||!SaveAll())return;
        var location=Path.Combine(Meta,"history",Path.GetRelativePath(folder,active));
        if(!Directory.Exists(location)){Notice("Este archivo todavía no tiene copias anteriores.");return;}
        var picker=new Microsoft.Win32.OpenFileDialog{InitialDirectory=location,Filter="Copia anterior|*.bak"};
        if(picker.ShowDialog()!=true)return;
        if(MessageBox.Show(this,"¿Restaurar esta copia de "+Path.GetFileName(active)+"?","Restaurar archivo",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var restored=File.ReadAllText(picker.FileName);
        File.WriteAllText(Path.Combine(location,Guid.NewGuid()+".bak"),Editor.Text);
        Atomic(active,restored);buffers[active]=originals[active]=restored;OpenText(active);Notice("Copia restaurada.");
    }
}
