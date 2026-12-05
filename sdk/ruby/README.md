# `ryd-sdk` (Ruby)

UniFFI-backed Ruby bindings for the `ryd` embedded Kubernetes cluster (`crates/ryd-sdk`).

## Coordinates

- Gem: `ryd-sdk`
- Registry: `https://rubygems.pkg.github.com/heimsbru`
- Platforms:
  - `x86_64-linux`
  - `aarch64-linux`
  - `arm64-darwin`

Each platform-specific `.gem` bundles the matching native shared library (`libryd_sdk.so` or `libryd_sdk.dylib`) under `lib/ryd_sdk/native/`, so `gem install ryd-sdk` automatically selects the right binary for your OS and architecture.

## Usage

```ruby
require "ryd"

cluster = RydSdk.start_cluster(RydSdk.default_cluster_config)
begin
  puts "API server: #{cluster.api_server_url}"
  puts cluster.kubeconfig_yaml
ensure
  cluster.stop
end
```

`RydSdkLoader` automatically resolves `ffi_lib "ryd_sdk"` to the bundled library under `lib/ryd_sdk/native/` (overridable via `RYD_NATIVE_LIB`).

## Local Binding Generation, Staging & Testing

Build the shared library and `uniffi-bindgen`, generate `sdk/ruby/lib/ryd_sdk.rb`, stage the native library under `sdk/ruby/lib/ryd_sdk/native/`, and run the Minitest suite:

```sh
cargo build --locked -p ryd-sdk --lib --bin uniffi-bindgen
./target/debug/uniffi-bindgen generate \
  --library target/debug/libryd_sdk.dylib \
  --language ruby \
  --out-dir sdk/ruby/lib
mkdir -p sdk/ruby/lib/ryd_sdk/native
cp target/debug/libryd_sdk.dylib sdk/ruby/lib/ryd_sdk/native/
ruby -I sdk/ruby/lib sdk/ruby/test/ryd_sdk_test.rb
```

To build a platform-specific gem locally:

```sh
cd sdk/ruby
RYD_GEM_PLATFORM=arm64-darwin gem build ryd-sdk.gemspec
```

## Publishing

Automated releases run via `.github/workflows/sdk-publish.yml` (`publish-ruby` job) on `sdk-v*` tags and `workflow_dispatch`.
