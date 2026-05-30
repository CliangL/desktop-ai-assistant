# Contributing

欢迎参与二次开发。这个项目目前处于早期版本，优先保持代码清晰、功能可验证、改动范围可控。

## Development Setup

Requirements:

- Windows 10/11
- .NET 10 SDK
- Optional: a Tavily API key if you want to run the web search service

Build:

```powershell
dotnet build DesktopAiAssistant.slnx
```

Run the desktop app:

```powershell
dotnet run --project src\DesktopAiAssistant\DesktopAiAssistant.csproj
```

Run the search service:

```powershell
$env:Tavily__ApiKey="your-tavily-api-key"
dotnet run --project src\DesktopAiAssistant.SearchService\DesktopAiAssistant.SearchService.csproj --launch-profile http
```

## Pull Request Guidelines

- Do not commit API keys, local databases, published binaries, or build output.
- Keep UI changes consistent with the current simple Windows floating assistant style.
- Include a short description of user-facing behavior changes.
- Run `dotnet build DesktopAiAssistant.slnx` before opening a pull request.

## Local Data

The app stores settings, encrypted provider keys, chat history, and copied attachments under:

```text
%LOCALAPPDATA%\DesktopAiAssistant
```

This folder is user data and must not be committed.
