using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PrismLocal;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, string> _sampleFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["main.tex"] = "\\documentclass{article}\n\\usepackage[utf8]{inputenc}\n\\usepackage{graphicx}\n\\usepackage{amsmath}\n\n\\title{Análisis del experimento}\n\\author{Equipo de investigación}\n\n\\begin{document}\n\\maketitle\n\n\\section{Introducción}\nEste proyecto de ejemplo estudia un sistema físico.\n\n\\section{Metodología}\nLas mediciones se realizaron en condiciones controladas.\n\n\\section{Resultados}\n\\includegraphics[width=0.8\\textwidth]{imagenes/experimento.png}\n\n\\end{document}",
        ["bibliografia.bib"] = "@article{ejemplo2025,\n  title   = {Un estudio de ejemplo},\n  author  = {García, Elena},\n  journal = {Revista de Muestras},\n  year    = {2025}\n}",
        ["analisis.py"] = "import numpy as np\n\nmediciones = np.array([1.2, 1.4, 1.3, 1.5])\nmedia = mediciones.mean()\nprint(f\"Media: {media:.2f}\")",
        ["simulacion.c"] = "#include <stdio.h>\n\nint main(void) {\n    puts(\"Simulación de muestra\");\n    return 0;\n}",
        ["README.md"] = "# Proyecto UDP\n\nProyecto de ejemplo para la interfaz de Prism Local.\n\nLos archivos mostrados aquí son datos de demostración."
    };

    private bool _chatPlaceholder = true;
    private bool _showingConversations;
    private bool _leftPanelVisible = true;
    private bool _rightPanelVisible = true;
    private readonly LocalInference _inference = new();
    private CancellationTokenSource? _chatCancellation;
    private readonly List<ChatTurn> _history = new();

    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => { _chatCancellation?.Cancel(); _inference.Dispose(); };
    }

    private void File_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string fileName } || !_sampleFiles.TryGetValue(fileName, out var contents))
        {
            SetStatus("La vista previa de imágenes se habilitará en otro hito.");
            return;
        }

        Editor.Text = contents;
        TabMain.Content = $"{fileName}  ×";
        UpdateLineNumbers(contents);
        SetStatus($"Archivo de demostración abierto: {fileName}");
    }

    private void TabMain_Click(object sender, RoutedEventArgs e) => LoadSample("main.tex");
    private void TabPython_Click(object sender, RoutedEventArgs e) => LoadSample("analisis.py");

    private void ToggleLeftPanel_Click(object sender, RoutedEventArgs e)
    {
        _leftPanelVisible = !_leftPanelVisible;
        LeftPaneColumn.Width = _leftPanelVisible ? new GridLength(258) : new GridLength(0);
        LeftSplitterColumn.Width = _leftPanelVisible ? new GridLength(5) : new GridLength(0);
        SetStatus(_leftPanelVisible ? "Explorador visible." : "Explorador contraído.");
    }

    private void ToggleRightPanel_Click(object sender, RoutedEventArgs e)
    {
        _rightPanelVisible = !_rightPanelVisible;
        PdfPaneColumn.Width = _rightPanelVisible ? new GridLength(420) : new GridLength(0);
        RightSplitterColumn.Width = _rightPanelVisible ? new GridLength(5) : new GridLength(0);
        SetStatus(_rightPanelVisible ? "Visor PDF visible." : "Visor PDF contraído.");
    }

    private void LoadSample(string fileName)
    {
        Editor.Text = _sampleFiles[fileName];
        TabMain.Content = $"{fileName}  ×";
        UpdateLineNumbers(Editor.Text);
    }

    private void UpdateLineNumbers(string text)
    {
        var count = Math.Max(20, text.Count(character => character == '\n') + 1);
        LineNumbers.Text = string.Join('\n', Enumerable.Range(1, count));
    }

    private void Search_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (FileSearchBox.Text == "Buscar archivos") FileSearchBox.Clear();
    }

    private void FileSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (FileList is null) return;
        var query = FileSearchBox.Text.Trim();
        foreach (var button in FindVisualChildren<Button>(FileList))
        {
            if (button.Tag is string name)
                button.Visibility = string.IsNullOrEmpty(query) || query == "Buscar archivos" || name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
    }

    private void ShowConversations_Click(object sender, RoutedEventArgs e)
    {
        _showingConversations = !_showingConversations;
        if (_showingConversations)
        {
            FileList.Children.Clear();
            FileList.Children.Add(new TextBlock { Text = "Conversaciones recientes", Foreground = new SolidColorBrush(Color.FromRgb(140, 154, 170)), Margin = new Thickness(5, 6, 0, 10) });
            FileList.Children.Add(new TextBlock { Text = "Hoy", Foreground = new SolidColorBrush(Color.FromRgb(115, 131, 149)), Margin = new Thickness(5, 4, 5, 4) });
            FileList.Children.Add(ConversationButton("Revisión del experimento"));
            FileList.Children.Add(ConversationButton("Estructura del documento"));
            FileList.Children.Add(new TextBlock { Text = "Ayer", Foreground = new SolidColorBrush(Color.FromRgb(115, 131, 149)), Margin = new Thickness(5, 14, 5, 4) });
            FileList.Children.Add(ConversationButton("Análisis de mediciones"));
            SetStatus("Conversaciones de demostración del proyecto.");
        }
        else
        {
            FileList.Children.Clear();
            // The project tree is kept simple in this milestone; reopening the sample restores the starter file list.
            FileList.Children.Add(new TextBlock { Text = "Proyecto_UDP", Foreground = new SolidColorBrush(Color.FromRgb(188, 200, 213)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 5, 0, 8) });
            foreach (var item in new[] { "main.tex", "bibliografia.bib", "experimento.png", "analisis.py", "simulacion.c", "README.md" })
                FileList.Children.Add(FileButton(item));
            SetStatus("Archivos de demostración del proyecto.");
        }
    }

    private Button FileButton(string fileName)
    {
        var button = new Button
        {
        Tag = fileName,
        Content = $"  ▤  {fileName}",
        HorizontalContentAlignment = HorizontalAlignment.Left,
        Background = Brushes.Transparent,
        BorderBrush = Brushes.Transparent,
        Padding = new Thickness(8, 5, 8, 5),
        Margin = new Thickness(0, 1, 0, 1),
            Foreground = new SolidColorBrush(Color.FromRgb(216, 224, 233)),
            Style = (Style)FindResource(typeof(Button))
        };
        button.Click += File_Click;
        return button;
    }

    private Button ConversationButton(string title)
    {
        var button = new Button
        {
            Content = $"  ◌  {title}",
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(8, 7, 8, 7),
            Foreground = new SolidColorBrush(Color.FromRgb(216, 224, 233)),
            Style = (Style)FindResource(typeof(Button))
        };
        button.Click += (_, _) => SetStatus($"Conversación de demostración: {title}");
        return button;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T typedChild) yield return typedChild;
            foreach (var descendant in FindVisualChildren<T>(child)) yield return descendant;
        }
    }

    private void ChatInput_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_chatPlaceholder) return;
        ChatInput.Clear();
        ChatInput.Foreground = new SolidColorBrush(Color.FromRgb(216, 224, 233));
        _chatPlaceholder = false;
    }

    private void ChatInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        SendChat();
    }

    private void SendChat_Click(object sender, RoutedEventArgs e) => SendChat();

    private async void SendChat()
    {
        if (_chatCancellation != null) { _chatCancellation.Cancel(); return; }
        var prompt = ChatInput.Text.Trim();
        if (_chatPlaceholder || string.IsNullOrWhiteSpace(prompt)) return;

        ChatMessages.Children.Add(ChatBubble("Tú", prompt, true));
        ChatInput.Clear();
        _chatCancellation = new CancellationTokenSource();
        SendButton.Content = "Cancelar";
        ChatInput.IsEnabled = false;
        ChatState.Text = " · Preparando respuesta local…";
        SetStatus("Comprobando memoria y runtime; la primera carga puede tardar varios minutos.");
        try
        {
            var messages = new List<ChatTurn> { new("system", "Eres el asistente de Prism Local. Responde en español. No tienes herramientas ni acceso a archivos del equipo; no afirmes haber leído o modificado archivos.") };
            messages.AddRange(_history);
            messages.Add(new("user", prompt));
            var answer = await _inference.CompleteAsync(messages, _chatCancellation.Token);
            _history.Add(new("user", prompt));
            _history.Add(new("assistant", answer));
            ChatMessages.Children.Add(ChatBubble("Modelo local", answer, false));
            ChatState.Text = " · Local conectado";
            SetStatus("Respuesta recibida desde llama.cpp en este equipo.");
        }
        catch (OperationCanceledException)
        {
            _inference.Stop();
            ChatMessages.Children.Add(ChatBubble("Prism Local", "Solicitud cancelada o tiempo de espera agotado. El motor se ha detenido.", false));
            ChatState.Text = " · Detenido";
        }
        catch (Exception exception)
        {
            ChatMessages.Children.Add(ChatBubble("No se pudo responder", exception.Message, false));
            ChatState.Text = " · No disponible";
            SetStatus("Consulta Ajustes para revisar el modelo y el runtime.");
        }
        finally
        {
            _chatCancellation.Dispose();
            _chatCancellation = null;
            ChatInput.IsEnabled = true;
            SendButton.Content = "Enviar ↑";
        }
        ChatScroll.ScrollToEnd();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_chatCancellation != null) return;
        _inference.Stop();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe") { ArgumentList = { _inference.SettingsPath }, UseShellExecute = false });
        SetStatus("Guarda los ajustes; se leerán al enviar el siguiente mensaje. Perfil CPU, solo texto.");
    }

    private void NewConversation_Click(object sender, RoutedEventArgs e)
    {
        if (_chatCancellation != null) return;
        _history.Clear();
        ChatMessages.Children.Clear();
        SetStatus("Nueva conversación local. El historial de este chat vive en memoria.");
    }

    private static Border ChatBubble(string speaker, string message, bool isUser)
    {
        var bubble = new Border
        {
            Background = new SolidColorBrush(isUser ? Color.FromRgb(35, 70, 63) : Color.FromRgb(23, 34, 48)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Margin = new Thickness(isUser ? 50 : 0, 3, isUser ? 0 : 20, 7),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 610
        };
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = speaker, Foreground = new SolidColorBrush(Color.FromRgb(169, 222, 201)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(209, 217, 226)) });
        bubble.Child = content;
        return bubble;
    }

    private void SetStatus(string message)
    {
        if (StatusMessage is not null) StatusMessage.Text = message;
    }
}
