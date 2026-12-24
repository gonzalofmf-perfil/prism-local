using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PrismLocal;

public sealed record ChatTurn(string role, string content);
public sealed class InferenceLengthException : Exception
{
    public string PartialText { get; }
    public InferenceLengthException(string partialText = "") : base("El motor alcanzó el límite de una generación.")
    {
        PartialText = partialText;
    }
}

public sealed class InferenceSettings
{
    public string Runtime { get; set; } = "AI/runtime/llama.cpp/llama-server.exe";
    public string Model { get; set; } = "AI/models/Nemotron-3.5-Bolt-E4B/Nemotron-3.5-Bolt-E4B-Q4_K_M.gguf";
    public string? Mmproj { get; set; } = null;
    public string? VisionModel { get; set; }
    public string? VisionMmproj { get; set; }
    public int Port { get; set; } = 8091;
    public int ContextSize { get; set; } = 4096;
    public int MaxTokens { get; set; } = 1100;
}

public sealed class LocalInference : IDisposable
{
    private static readonly TimeSpan StartupLimit = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ResponseIdleLimit = TimeSpan.FromMinutes(2);
    public event Action<string>? Progress;
    public void ReportProgress(string text)=>Progress?.Invoke(text);
    private Process? _process;
    private bool _vision;
    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly object _logLock = new();
    public string Root { get; }
    public string SettingsPath => Path.Combine(Root, "Data/settings/inference.json");
    public string LogPath => Path.Combine(Root, "Data/logs/llama-server.log");
    public InferenceSettings Settings { get; private set; } = new();

    public LocalInference()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "AI"))) directory = directory.Parent;
        Root = directory?.FullName ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        if (!File.Exists(SettingsPath)) File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    private string Resolve(string path) => Path.GetFullPath(path, Root);

    public void Validate()
    {
        Settings = JsonSerializer.Deserialize<InferenceSettings>(File.ReadAllText(SettingsPath)) ?? throw new InvalidOperationException("Configuración vacía.");
        if (Settings.Port is < 1024 or > 65535 || Settings.ContextSize is < 512 or > 32768 || Settings.MaxTokens < 1 || Settings.MaxTokens >= Settings.ContextSize)
            throw new InvalidOperationException("Revisa puerto, contexto y máximo de tokens en los ajustes.");
        if (!File.Exists(Resolve(Settings.Runtime))) throw new FileNotFoundException("No se encuentra llama-server. Revisa los ajustes.");
        if (!string.IsNullOrWhiteSpace(Settings.Mmproj) && !File.Exists(Resolve(Settings.Mmproj))) throw new FileNotFoundException("No se encuentra el componente visual mmproj. Revisa los ajustes.");
        using var model = File.OpenRead(Resolve(Settings.Model));
        Span<byte> magic = stackalloc byte[4];
        if (model.Read(magic) != 4 || !magic.SequenceEqual("GGUF"u8)) throw new InvalidDataException("El modelo no tiene una cabecera GGUF válida.");
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref memory)) throw new InvalidOperationException("No se pudo comprobar la RAM disponible.");
        // llama.cpp memory-maps the weights. Reserve space for the active context and Windows.
        var required = Math.Min((ulong)model.Length, 1536UL << 20) + (768UL << 20);
        if (model.Length > (long)memory.TotalPhysical) required = (ulong)model.Length;
        if (memory.AvailablePhysical < required)
            throw new InvalidOperationException($"Memoria insuficiente para este perfil CPU: {memory.TotalPhysical / 1073741824d:F1} GiB de RAM total, {memory.AvailablePhysical / 1073741824d:F1} GiB libres; se estiman al menos {required / 1073741824d:F1} GiB libres. El modelo no se ha cargado. Usa un equipo con más RAM o configura un GGUF más pequeño.");
    }

    private void Log(string? line)
    {
        if (line == null) return;
        lock (_logLock)
        {
            try { File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {line}{Environment.NewLine}"); }
            catch (IOException) { /* A logging failure must not crash the UI thread. */ }
        }
    }

    public async Task EnsureStartedAsync(CancellationToken cancellationToken, bool vision = false)
    {
        if (_process is { HasExited: false }&&_vision==vision) return;
        Stop();
        Progress?.Invoke("Comprobando el modelo y la memoria disponible…");
        Validate();
        if(vision&&!string.IsNullOrWhiteSpace(Settings.VisionModel)){
            Settings.Model=Settings.VisionModel;Settings.Mmproj=Settings.VisionMmproj;
            if(!File.Exists(Resolve(Settings.Model))||string.IsNullOrWhiteSpace(Settings.Mmproj)||!File.Exists(Resolve(Settings.Mmproj)))throw new InvalidOperationException("Falta el modelo visual o su proyector.");
        }
        _vision=vision;
        // Never attach to a server owned by another application.
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, Settings.Port);
        try { listener.Start(); } catch (System.Net.Sockets.SocketException) {
            var alternative=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);alternative.Start();Settings.Port=((System.Net.IPEndPoint)alternative.LocalEndpoint).Port;alternative.Stop();
            Progress?.Invoke("Abriendo un motor local independiente para esta ventana…");
        }
        finally { listener.Stop(); }
        var start = new ProcessStartInfo(Resolve(Settings.Runtime)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Root };
        foreach (var argument in new[] { "--model", Resolve(Settings.Model), "--host", "127.0.0.1", "--port", Settings.Port.ToString(), "--ctx-size", Settings.ContextSize.ToString(), "--n-gpu-layers", "0", "--parallel", "1", "--threads", "4", "--batch-size", "256", "--ubatch-size", "128", "--jinja", "--no-webui" }) start.ArgumentList.Add(argument);
        if (!string.IsNullOrWhiteSpace(Settings.Mmproj)) { start.ArgumentList.Add("--mmproj"); start.ArgumentList.Add(Resolve(Settings.Mmproj));start.ArgumentList.Add("--no-mmproj-offload");start.ArgumentList.Add("--image-max-tokens");start.ArgumentList.Add("512"); }
        _process = new Process { StartInfo = start };
        _process.OutputDataReceived += (_, e) => Log(e.Data);
        _process.ErrorDataReceived += (_, e) => Log(e.Data);
        try
        {
            Progress?.Invoke("Cargando la IA local en memoria…");
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(StartupLimit);
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (_process.HasExited) throw new InvalidOperationException($"llama.cpp terminó con código {_process.ExitCode}. Consulta {LogPath}");
                try
                {
                    using var response = await _http.GetAsync($"http://127.0.0.1:{Settings.Port}/health", timeout.Token);
                    if (response.IsSuccessStatusCode) return;
                }
                catch (HttpRequestException) { }
                await Task.Delay(500, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Stop();
            throw new TimeoutException("El modelo local no terminó de cargar. Comprueba el perfil y la memoria disponible en Ajustes del modelo.");
        }
        catch { Stop(); throw; }
    }

    public async Task<string> CompleteAsync(IReadOnlyList<ChatTurn> messages, CancellationToken cancellationToken, bool structured = false, IReadOnlyList<string>? images = null, string? editSource = null, int? maxTokensOverride=null, string[]? stop=null)
    {
        await EnsureStartedAsync(cancellationToken, images is { Count: > 0 });
        try
        {
            return await GenerateAsync(messages, cancellationToken, structured, images, editSource, maxTokensOverride, stop);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or TimeoutException)
        {
            Log("Reiniciando el motor tras una solicitud interrumpida: " + ex.Message);
            Stop();
            Progress?.Invoke("Reconectando con el motor local y reintentando la solicitud…");
            await EnsureStartedAsync(cancellationToken, images is { Count: > 0 });
            try
            {
                return await GenerateAsync(messages, cancellationToken, structured, images, editSource, maxTokensOverride, stop);
            }
            catch (Exception retryError) when (!cancellationToken.IsCancellationRequested && retryError is HttpRequestException or TimeoutException)
            {
                Stop();
                throw;
            }
        }
    }

    private async Task<string> GenerateAsync(IReadOnlyList<ChatTurn> messages, CancellationToken cancellationToken,
        bool structured, IReadOnlyList<string>? images, string? editSource, int? maxTokensOverride, string[]? stop)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(ResponseIdleLimit);
        try
        {
            return await ReadGenerationAsync(messages, idle, structured, images, editSource, maxTokensOverride, stop);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("El motor local dejó de responder durante la edición. El código se conserva.");
        }
        catch (IOException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("Se interrumpió la conexión con el motor local.", ex);
        }
    }

    private async Task<string> ReadGenerationAsync(IReadOnlyList<ChatTurn> messages, CancellationTokenSource idle,
        bool structured, IReadOnlyList<string>? images, string? editSource, int? maxTokensOverride, string[]? stop)
    {
        object wireMessages=messages;
        if(images is {Count: >0}){
            if(string.IsNullOrWhiteSpace(Settings.VisionMmproj??Settings.Mmproj))throw new InvalidOperationException("Este modelo no tiene visión configurada. Usa adjuntos de texto u OCR.");
            var wire=messages.Select(t=>new Dictionary<string,object>{{"role",t.role},{"content",t.content}}).ToList();
            var parts=new List<object>{new {type="text",text=messages[^1].content}};
            parts.AddRange(images.Select(data=>(object)new {type="image_url",image_url=new {url=data}}));wire[^1]["content"]=parts;wireMessages=wire;
        }
        var payload = new Dictionary<string, object> { ["messages"] = wireMessages, ["max_tokens"] = Settings.MaxTokens, ["stream"] = true, ["temperature"] = 0.1, ["chat_template_kwargs"]=new {enable_thinking=false} };
        if(maxTokensOverride.HasValue)payload["max_tokens"]=Math.Clamp(maxTokensOverride.Value,1,Settings.ContextSize-256);
        if(stop is {Length:>0})payload["stop"]=stop;
        object beforeSchema=editSource==null?new {type=new[]{"string","null"}}:new Dictionary<string,object?>{{"enum",new object?[]{editSource,null}}};
        object afterSchema=editSource==@"\begin{document}"?new {type="string",pattern=@"^\\begin\{document\}"}:(object)new {type=new[]{"string","null"}};
        if (structured) payload["response_format"] = new { type = "json_schema", json_schema = new { name="document_change", strict=true, schema=new {type="object",properties=new {message=new {type="string"},before=beforeSchema,after=afterSchema},required=new[]{"message","before","after"},additionalProperties=false} } };
        Progress?.Invoke(images is {Count: >0}?"Analizando el documento y las imágenes…":"Redactando la respuesta y la propuesta de edición…");
        using var request=new HttpRequestMessage(HttpMethod.Post,$"http://127.0.0.1:{Settings.Port}/v1/chat/completions"){Content=JsonContent.Create(payload)};
        using var response = await _http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,idle.Token);
        if(response.IsSuccessStatusCode){
            using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(idle.Token));var answerText=new System.Text.StringBuilder();int chunks=0;string? finishReason=null;bool done=false;
            while(await reader.ReadLineAsync(idle.Token) is string line){
                if(!line.StartsWith("data: "))continue;var data=line[6..];if(data=="[DONE]"){done=true;break;}
                using var item=JsonDocument.Parse(data);var choices=item.RootElement.GetProperty("choices");if(choices.GetArrayLength()==0)continue;var choice=choices[0];
                if(choice.TryGetProperty("finish_reason",out var reason)&&reason.ValueKind==JsonValueKind.String)finishReason=reason.GetString();
                if (!choice.TryGetProperty("delta", out var delta)) continue;
                if (delta.TryGetProperty("reasoning_content", out var reasoning) && reasoning.ValueKind == JsonValueKind.String)
                    idle.CancelAfter(ResponseIdleLimit);
                if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String &&
                    content.GetString() is { Length: > 0 } fragment)
                {
                    idle.CancelAfter(ResponseIdleLimit);
                    answerText.Append(fragment);
                    if (++chunks % 16 == 0) Progress?.Invoke($"Generando la propuesta · {answerText.Length} caracteres recibidos…");
                }
            }
            if (!done && finishReason == null) throw new HttpRequestException("El motor interrumpió la respuesta antes de completarla.");
            if(finishReason=="length")throw new InferenceLengthException(answerText.ToString());
            return answerText.Length>0?answerText.ToString():throw new InvalidOperationException("La IA no devolvió contenido. El documento se conserva.");
        }
        var body = await response.Content.ReadAsStringAsync(idle.Token);
        if (body.Contains("exceed_context_size_error", StringComparison.Ordinal))
            throw new InferenceLengthException();
        if ((int)response.StatusCode >= 500)
            throw new HttpRequestException($"El motor local respondió con un error ({(int)response.StatusCode}).");
        throw new InvalidOperationException($"Error de inferencia ({(int)response.StatusCode}): {body[..Math.Min(body.Length, 1200)]}");
    }

    public void Stop()
    {
        if (_process == null) return;
        try { if (!_process.HasExited) { _process.Kill(entireProcessTree: true); _process.WaitForExit(3000); } }
        finally { _process.Dispose(); _process = null; }
    }

    public void Dispose() { Stop(); _http.Dispose(); }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
