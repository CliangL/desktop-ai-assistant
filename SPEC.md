# Desktop AI Assistant V1 Spec

## Product Positioning

Desktop AI Assistant is a Windows floating AI chat tool. In its idle state it shows a draggable always-on-top round AI icon. Left clicking opens a compact chat window; right clicking opens quick actions.

## V1 Scope

- Floating ball can be dragged, stays on top, and saves its position.
- Chat window can be resized and saves its size.
- Left click opens chat; right click opens settings, attachment, language, and exit actions.
- Chat window stays open until the user closes or hides it manually.
- Pressing Enter sends the current message; Shift+Enter inserts a newline.
- Chinese and English UI switch.
- Windows startup toggle.
- Local provider API keys saved by the current Windows user and protected with DPAPI.
- Providers: OpenAI, DeepSeek, Qwen, and custom OpenAI-compatible endpoints.
- Provider model lists are fetched from `/models` when available.
- Vision capability is inferred from known model naming patterns.
- Chat completions use streaming output.
- Supported attachment types: PDF, DOCX, XLSX, XLS, CSV, TXT, and images.
- Legacy `.doc` is detected; if parsing fails, users are prompted to convert to `.docx`.
- Up to 10 images can be sent together.
- Local SQLite chat history supports search, rename, and clear all.
- Unified web search service returns visible source results.

## Components

- `src/DesktopAiAssistant`: WPF desktop client.
- `src/DesktopAiAssistant.SearchService`: ASP.NET Core Tavily search proxy.

## Data Storage

Runtime data is stored under:

```text
%LOCALAPPDATA%\DesktopAiAssistant
```

This includes app settings, encrypted API keys, chat history, and copied attachments. Runtime data is not part of the repository.

## V1 Boundaries

- Scanned PDF OCR is not implemented.
- Full `.doc` binary parsing may be limited; users can convert to `.docx`.
- No account system.
- No auto-updater.
- No code signing or production installer yet.
- No global hotkey.
- No screenshot capture.
