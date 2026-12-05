# `Ryd.Sdk` (.NET / NuGet)

P/Invoke .NET 8 SDK for the `ryd` embedded Kubernetes cluster (`crates/ryd-sdk`).

## Packages

- `Ryd.Sdk` — managed C# API (`RydSdk`, `ClusterConfig`, `ClusterHandle`, `ClusterMode`) and pure-managed `ZstdSharp.Port` native loader (`NativeLoader`).
- `Ryd.Sdk.runtime.linux-x64` — zstd-compressed `libryd_sdk.so` for `linux-x64`.
- `Ryd.Sdk.runtime.linux-arm64` — zstd-compressed `libryd_sdk.so` for `linux-arm64`.
- `Ryd.Sdk.runtime.osx-arm64` — zstd-compressed `libryd_sdk.dylib` for `osx-arm64`.

Repository: `https://nuget.pkg.github.com/heimsbru/index.json`

```xml
<ItemGroup>
  <PackageReference Include="Ryd.Sdk" Version="0.1.0" />
  <PackageReference Include="Ryd.Sdk.runtime.linux-x64" Version="0.1.0" />
  <!-- Or Ryd.Sdk.runtime.linux-arm64 / Ryd.Sdk.runtime.osx-arm64 -->
</ItemGroup>
```

## Usage

```csharp
using Ryd.Sdk;

using ClusterHandle cluster = RydSdk.StartCluster(RydSdk.DefaultClusterConfig());
Console.WriteLine($"API server: {cluster.ApiServerUrl}");
Console.WriteLine(cluster.KubeconfigYaml);
cluster.Stop();
```

`RydSdk` calls `NativeLoader.EnsureLoaded()`, which locates `runtimes/<rid>/native/libryd_sdk.{so,dylib}.zst`, verifies the optional `.sha256` checksum, decompresses into `~/.cache/ryd/native/<sha256>/` (overridable via `RYD_CACHE_DIR`), and registers a `NativeLibrary.SetDllImportResolver` for `ryd_sdk`.

## Local Staging & Testing

Build the stripped `dist` native library, compress with `zstd -19`, stage into `sdk/dotnet/runtimes/<rid>/native/`, and run `dotnet test`:

```sh
cargo build --locked --profile dist -p ryd-sdk
mkdir -p sdk/dotnet/runtimes/osx-arm64/native
zstd -19 -f target/dist/libryd_sdk.dylib -o sdk/dotnet/runtimes/osx-arm64/native/libryd_sdk.dylib.zst
(cd target/dist && shasum -a 256 libryd_sdk.dylib) > sdk/dotnet/runtimes/osx-arm64/native/libryd_sdk.dylib.sha256
dotnet test sdk/dotnet/Ryd.Sdk.Tests/Ryd.Sdk.Tests.csproj
```

For Linux `x86_64` / `aarch64`, stage `libryd_sdk.so.zst` and `libryd_sdk.so.sha256` under `sdk/dotnet/runtimes/linux-x64/native/` or `sdk/dotnet/runtimes/linux-arm64/native/`.

## Publishing

Automated releases run via `.github/workflows/sdk-publish.yml` (`publish-nuget` job) on `sdk-v*` tags and `workflow_dispatch`.
