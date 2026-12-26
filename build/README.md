# Cassy

Capture HTTP requests in ASP.NET Core and replay them against a test deployment.
Cassy supports .NET 8 and .NET 10.

- Start with **Cassy.Core** and a [storage provider](https://github.com/joeltankam/Cassy/tree/master/docs/providers).
- Use **Cassy.Replay.Api** to expose replay endpoints or **Cassy.Replay.Core** to build a custom replay client.
- Install **Cassy.Replay.Cli** with `dotnet tool install --global Cassy.Replay.Cli`.
  Run `cassy-replay preview file -d ./recordings` to inspect captures without sending requests.

Review [filtering and redaction](https://github.com/joeltankam/Cassy/blob/master/docs/filtering.md)
before recording sensitive traffic.

[Getting started](https://github.com/joeltankam/Cassy/blob/master/docs/getting-started.md) ·
[Release notes](https://github.com/joeltankam/Cassy/releases)
