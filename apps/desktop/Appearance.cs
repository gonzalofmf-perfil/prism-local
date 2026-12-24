using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace PrismLocal;
public static class Appearance
{
    static string Setting{get{using var ai=new LocalInference();return Path.Combine(ai.Root,"Data/settings/appearance.txt");}}
    public static bool Light{get;private set;}
    public static void Apply(Window window){
        var choice=File.Exists(Setting)?File.ReadAllText(Setting):"Oscuro";
        Light=choice=="Claro"||(choice=="Sistema"&&(int?)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",0)==1);
        foreach(var pair in new[]{("WindowBg",Light?"#FFFFFF":"#090909"),("PanelBg",Light?"#F3F3F3":"#171717"),("ControlBg",Light?"#E7E7E7":"#202020"),("TextFg",Light?"#171717":"#EEEEEE"),("MutedFg",Light?"#555555":"#AAAAAA"),("DividerBg",Light?"#CCCCCC":"#292929")})window.Resources[pair.Item1]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Item2));
        if(window.FindName("Editor") is ICSharpCode.AvalonEdit.TextEditor editor){editor.Foreground=(Brush)window.Resources["TextFg"];editor.SyntaxHighlighting=Light?null:ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinition("Prism LaTeX");}
    }
    public static void Choose(Window window,Action? changed=null){var menu=new ContextMenu();foreach(var name in new[]{"Sistema","Claro","Oscuro"}){var item=new MenuItem{Header=name};item.Click+=(_,_)=>{File.WriteAllText(Setting,name);Apply(window);changed?.Invoke();};menu.Items.Add(item);}menu.IsOpen=true;}
}
