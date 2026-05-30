# 桌面AI助手 / Desktop AI Assistant

Windows desktop floating AI chat assistant. It shows a draggable always-on-top floating ball, opens a clean chat window on left click, and supports multiple AI providers, file analysis, local chat history, and a unified web search service.

## Features

- Draggable floating AI ball with a glass-style round icon.
- Left click opens the chat window; right click opens quick actions such as settings, attachments, language, and exit.
- OpenAI-compatible chat flow with streaming output.
- Built-in providers for OpenAI, DeepSeek, Qwen, plus custom OpenAI-compatible endpoints.
- Model list can be fetched from provider `/models` endpoints when supported.
- File analysis for PDF, Word, Excel, CSV, text, and images.
- Up to 10 images can be sent together.
- Local SQLite chat history with search, rename, and clear-all support.
- Chinese and English UI switch.
- Windows startup toggle.
- Optional ASP.NET Core search service for fresh web results.

## Architecture

```text
src/DesktopAiAssistant
  WPF desktop app, floating ball, chat UI, settings, local storage, AI clients

src/DesktopAiAssistant.SearchService
  ASP.NET Core search proxy service backed by Tavily
```

Local user data is stored outside the repository:

```text
%LOCALAPPDATA%\DesktopAiAssistant
```

API keys saved by the desktop app are encrypted for the current Windows user with Windows Data Protection API.

## Requirements

- Windows 10/11
- .NET 10 SDK
- Optional: Tavily API key for the web search service

## Build

```powershell
dotnet build DesktopAiAssistant.slnx
```

## Run

Desktop app:

```powershell
dotnet run --project src\DesktopAiAssistant\DesktopAiAssistant.csproj
```

Search service:

```powershell
$env:Tavily__ApiKey="your-tavily-api-key"
dotnet run --project src\DesktopAiAssistant.SearchService\DesktopAiAssistant.SearchService.csproj --launch-profile http
```

Default search service URL:

```text
http://localhost:5101
```

## Configuration

Provider API keys are configured in the app settings window and stored locally on the user's machine.

The search service should be configured with environment variables or local user secrets. Do not commit real keys:

```powershell
$env:Tavily__ApiKey="your-tavily-api-key"
```

## Publish

Desktop app:

```powershell
dotnet publish src\DesktopAiAssistant\DesktopAiAssistant.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish\DesktopAiAssistant
```

Search service:

```powershell
dotnet publish src\DesktopAiAssistant.SearchService\DesktopAiAssistant.SearchService.csproj -c Release -o publish\SearchService
```

`publish/`, `bin/`, and `obj/` are intentionally ignored by Git. Build and installer outputs should be attached to releases, not committed to source control.

## Current V1 Notes

- Legacy `.doc` files are detected, but users may need to convert them to `.docx` if parsing fails.
- Scanned PDFs do not have OCR yet.
- Custom endpoints need OpenAI-compatible chat completions. If model listing is not supported, the app can show that automatic model retrieval is unavailable.
- The first version does not include account sync, auto-update, code signing, or a production installer.

## License

MIT License. See [LICENSE](LICENSE).
