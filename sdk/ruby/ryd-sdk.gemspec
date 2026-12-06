# frozen_string_literal: true

NATIVE_LIBS = {
  "x86_64-linux" => "lib/ryd_sdk/native/libryd_sdk.so",
  "aarch64-linux" => "lib/ryd_sdk/native/libryd_sdk.so",
  "arm64-darwin" => "lib/ryd_sdk/native/libryd_sdk.dylib"
}.freeze

Gem::Specification.new do |spec|
  sdk_version = ENV.fetch("SDK_VERSION", "").strip
  sdk_version = "0.1.0" if sdk_version.empty?
  base_version = sdk_version.downcase.tr("-", ".")
  gem_platform = ENV.fetch("RYD_GEM_PLATFORM", "").strip

  spec.name = "ryd-sdk"
  spec.version = if gem_platform.empty?
    base_version
  else
    platform_suffix = gem_platform.downcase.gsub(/[^0-9a-z]+/, ".")
    "#{base_version}.#{platform_suffix}"
  end
  spec.authors = ["ryd contributors"]
  spec.summary = "UniFFI-backed embedded Kubernetes cluster SDK for Ruby"
  spec.description = "Embeds an in-process Kubernetes control plane (or full OCI node) in Ruby applications via UniFFI and FFI."
  spec.homepage = "https://github.com/heimsbru/ryd"
  spec.license = "ISC"
  spec.required_ruby_version = ">= 2.6.0"

  spec.metadata = {
    "homepage_uri" => spec.homepage,
    "source_code_uri" => spec.homepage,
    "github_repo" => spec.homepage
  }

  bundled_files = Dir["lib/**/*.rb"] + ["README.md"]
  unless gem_platform.empty?
    native_lib = NATIVE_LIBS.fetch(gem_platform) do
      raise ArgumentError, "Unsupported RYD_GEM_PLATFORM=#{gem_platform.inspect} (expected one of: #{NATIVE_LIBS.keys.join(', ')})"
    end
    unless File.exist?(File.expand_path(native_lib, __dir__))
      raise "Missing staged native library #{native_lib} for RYD_GEM_PLATFORM=#{gem_platform}"
    end

    spec.platform = Gem::Platform.new(gem_platform)
    bundled_files << native_lib
  end

  spec.files = bundled_files.uniq
  spec.require_paths = ["lib"]

  spec.add_dependency "ffi", "~> 1.17"
end
