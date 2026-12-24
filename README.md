# Prism Local

Editor de LaTeX para Windows con biblioteca de proyectos, vista previa del PDF, navegación al código mediante SyncTeX y un asistente local de edición. El asistente propone cambios que puedes revisar antes de aplicarlos.

## Instalación

Necesitas Windows x64, PowerShell 7, el SDK de .NET 9, WebView2 y espacio para el modelo de 6,18 GB y los archivos temporales. Ejecuta desde la raíz del repositorio:

```powershell
./Instalar.ps1
dotnet run --project apps/desktop -c Release
```

El instalador compila la aplicación, prepara la caché de Tectonic y descarga los motores y el modelo. Si ya tienes el archivo GGUF de la misma versión, puedes pasar su ruta absoluta con `./Instalar.ps1 -ModeloLocal "ruta-al-modelo.gguf"`.

El asistente utiliza [NVIDIA Nemotron 3.5 Bolt E4B Q4_K_M](https://huggingface.co/lmstudio-community/NVIDIA-Nemotron-3.5-Bolt-E4B-GGUF) con [llama.cpp b12977](https://github.com/ggml-org/llama.cpp/releases/tag/b12977). El primer mensaje inicia el servidor local en CPU y la aplicación se conecta por HTTP a 127.0.0.1. La carga inicial puede tardar. Los pesos se descargan por separado y están sujetos a sus condiciones de uso.

## Uso

Crea un proyecto en la biblioteca y abre su archivo principal. Escribe una petición en el chat y revisa la propuesta. Pulsa **Compilar** para generar la vista previa y **Guardar PDF** para exportarla. Tectonic utiliza la caché local. Si un documento necesita paquetes adicionales, puedes proporcionar un catálogo compatible en `LaTeX/bundle.zip`.

La aplicación guarda documentos en `Projects/` y preferencias en `Data/`. La configuración de inferencia se crea al iniciar por primera vez en `Data/settings/inference.json`.

## Prueba de conexión

```powershell
dotnet run --project tests/InferenceChecks -c Release -- --chat
```

La prueba pide al modelo que sume siete y cinco. La respuesta esperada es `12`. Se verificó la conexión con la variante local del GGUF admitida por `-ModeloLocal`. La revisión descargada por defecto tiene una huella SHA-256 distinta.
