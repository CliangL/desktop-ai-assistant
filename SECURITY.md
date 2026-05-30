# Security Policy

## Supported Versions

The project is currently in early development. Security fixes are handled on the main branch until a stable release process exists.

## Secrets

Do not commit real API keys, tokens, local databases, `.env` files, certificates, or published binaries.

The desktop app stores provider API keys locally and encrypts them with Windows Data Protection API for the current Windows user. The search service reads its Tavily API key from configuration, preferably through environment variables such as `Tavily__ApiKey`.

## Reporting a Vulnerability

If you find a vulnerability, please open a private security advisory on GitHub if the repository supports it, or contact the maintainer privately. Include:

- affected version or commit
- reproduction steps
- expected and actual impact
- suggested fix, if known
