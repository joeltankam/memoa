#!/usr/bin/env bash
# Run after a Release build. Use a fresh content root so existing captures cannot make this check pass.
set -euo pipefail

root=$(mktemp -d)
server=''
cleanup() {
  if [[ -n ${server:-} ]]; then
    kill "$server" 2>/dev/null || true
    wait "$server" 2>/dev/null || true
  fi
  rm -rf -- "$root"
}
trap cleanup EXIT

# Compile the complete programs from the guides against both library targets.
# The reader's application lives outside the repository and does not inherit our build settings.
mkdir "$root/example"
cat > "$root/example/Example.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$PWD/src/Memoa.Sinks.File/Memoa.Sinks.File.csproj" />
    <ProjectReference Include="$PWD/src/Memoa.Replay.Api/Memoa.Replay.Api.csproj" />
  </ItemGroup>
</Project>
EOF

for guide in README.md docs/replay-api.md docs/custom-sinks.md; do
  echo "Checking $guide"
  awk '/^```csharp/ { block=1; next } /^```/ && block { exit } block' "$guide" > "$root/example/Program.cs"
  dotnet build "$root/example" -c Release --nologo -v:q
done

base=http://127.0.0.1:5080
dotnet artifacts/bin/Memoa.Sample.Local/release/Memoa.Sample.Local.dll \
  --contentRoot "$root" --urls "$base" > "$root/server.log" 2>&1 &
server=$!

for attempt in {1..60}; do
  if ! kill -0 "$server" 2>/dev/null; then
    cat "$root/server.log"
    exit 1
  fi
  if curl -fs --max-time 1 "$base/health" >/dev/null; then break; fi
  sleep 0.5
done
curl -fsS --max-time 10 "$base/health" >/dev/null
curl -fsS --max-time 10 "$base/hello" | grep -Fx 'Hello from Memoa!'

# A client can receive the response just before the middleware finishes its inline write.
for attempt in {1..50}; do
  if [[ -d "$root/captures" ]] && [[ -n $(find "$root/captures" -name '*.json' -print -quit) ]]; then
    break
  fi
  sleep 0.1
done

# Read the entire directory. Even one captured health check should fail the example.
for tfm in net8.0 net10.0; do
  tool="artifacts/bin/Memoa.Replay.Cli/release_$tfm/Memoa.Replay.Cli.dll"
  dotnet "$tool" preview file -d "$root/captures" > "$root/preview.txt"
  grep -Fx '[PREVIEW] GET /hello' "$root/preview.txt"
  grep -Fx 'Preview complete: 1 total, 1 succeeded, 0 failed' "$root/preview.txt"
done
