# frozen_string_literal: true

require "ffi"
require "rbconfig"

module RydSdkLoader
  module_function

  def native_library_name
    case RbConfig::CONFIG["host_os"]
    when /darwin/i
      "libryd_sdk.dylib"
    when /linux/i
      "libryd_sdk.so"
    else
      FFI.map_library_name("ryd_sdk")
    end
  end

  def native_library_path
    override = ENV.fetch("RYD_NATIVE_LIB", "").strip
    return override unless override.empty?

    File.expand_path("ryd_sdk/native/#{native_library_name}", __dir__)
  end

  def install_ffi_hook!
    native_path = native_library_path
    return unless File.exist?(native_path)
    return if FFI::Library.instance_variable_get(:@ryd_sdk_hooked)

    FFI::Library.module_eval do
      alias_method :ryd_sdk_orig_ffi_lib, :ffi_lib

      define_method(:ffi_lib) do |*names|
        resolved = names.map do |name|
          name.to_s == "ryd_sdk" ? native_path : name
        end
        ryd_sdk_orig_ffi_lib(*resolved)
      end
    end
    FFI::Library.instance_variable_set(:@ryd_sdk_hooked, true)
  end

  def load!
    install_ffi_hook!
    require_relative "ryd_sdk"
  end
end

RydSdkLoader.install_ffi_hook!
