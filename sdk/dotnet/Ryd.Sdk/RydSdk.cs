using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ryd.Sdk;

/// <summary>
/// Execution mode for an embedded <c>ryd</c> cluster.
/// </summary>
public enum ClusterMode : uint
{
    /// <summary>
    /// Runs the control plane only (datastore, PKI, API server, controller manager).
    /// </summary>
    ControlPlane = 0,

    /// <summary>
    /// Runs a full single-node cluster including the OCI CRI runtime and kubelet.
    /// </summary>
    FullNode = 1,
}

/// <summary>
/// Configuration for launching an embedded <c>ryd</c> Kubernetes cluster.
/// </summary>
public sealed class ClusterConfig
{
    /// <summary>
    /// Optional directory for persistent datastore and PKI state.
    /// When <see langword="null"/>, a temporary directory is created and removed on shutdown.
    /// </summary>
    public string? DataDir { get; set; }

    /// <summary>
    /// IP address the API server HTTPS listener binds to.
    /// </summary>
    public string BindAddress { get; set; } = "127.0.0.1";

    /// <summary>
    /// HTTPS port for the API server (<c>0</c> selects an ephemeral port).
    /// </summary>
    public ushort Port { get; set; }

    /// <summary>
    /// Cluster name written into the generated kubeconfig.
    /// </summary>
    public string ClusterName { get; set; } = "ryd";

    /// <summary>
    /// Execution mode (<see cref="ClusterMode.ControlPlane"/> or <see cref="ClusterMode.FullNode"/>).
    /// </summary>
    public ClusterMode Mode { get; set; } = ClusterMode.ControlPlane;
}

/// <summary>
/// Exception thrown when an embedded <c>ryd</c> cluster operation fails.
/// </summary>
public sealed class RydSdkException : Exception
{
    public RydSdkException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Entry point for launching embedded <c>ryd</c> Kubernetes clusters from .NET.
/// </summary>
public static class RydSdk
{
    /// <summary>
    /// Returns the default embedded cluster configuration (<c>127.0.0.1</c>, ephemeral port, control plane only).
    /// </summary>
    public static ClusterConfig DefaultClusterConfig() => new();

    /// <summary>
    /// Returns an embedded cluster configuration with a full OCI node runtime (<see cref="ClusterMode.FullNode"/>).
    /// </summary>
    public static ClusterConfig FullNodeClusterConfig() => new()
    {
        Mode = ClusterMode.FullNode,
    };

    /// <summary>
    /// Boots an in-process datastore, cluster PKI, API server, and controller manager.
    /// </summary>
    public static ClusterHandle StartCluster(ClusterConfig? config = null)
    {
        NativeLoader.EnsureLoaded();
        ClusterConfig cfg = config ?? DefaultClusterConfig();

        IntPtr handlePtr = NativeMethods.ryd_sdk_start_cluster(
            cfg.DataDir,
            cfg.BindAddress,
            cfg.Port,
            cfg.ClusterName,
            (uint)cfg.Mode,
            out IntPtr errorPtr);

        if (handlePtr == IntPtr.Zero)
        {
            string message = TakeNativeString(errorPtr) ?? "failed to start embedded ryd cluster";
            throw new RydSdkException(message);
        }

        if (errorPtr != IntPtr.Zero)
        {
            NativeMethods.ryd_sdk_string_free(errorPtr);
        }

        var safeHandle = new SafeClusterHandle(handlePtr);
        try
        {
            string apiServerUrl = TakeNativeString(NativeMethods.ryd_sdk_cluster_api_server_url(safeHandle))
                ?? throw new RydSdkException("native library returned null api_server_url");
            string kubeconfigYaml = TakeNativeString(NativeMethods.ryd_sdk_cluster_kubeconfig_yaml(safeHandle))
                ?? throw new RydSdkException("native library returned null kubeconfig_yaml");
            string caCertPem = TakeNativeString(NativeMethods.ryd_sdk_cluster_ca_cert_pem(safeHandle))
                ?? throw new RydSdkException("native library returned null ca_cert_pem");

            return new ClusterHandle(safeHandle, apiServerUrl, kubeconfigYaml, caCertPem);
        }
        catch
        {
            safeHandle.Dispose();
            throw;
        }
    }

    internal static string? TakeNativeString(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(ptr);
        }
        finally
        {
            NativeMethods.ryd_sdk_string_free(ptr);
        }
    }
}

/// <summary>
/// Handle to a running embedded <c>ryd</c> cluster.
/// Stopping happens explicitly via <see cref="Stop"/> or automatically on <see cref="Dispose"/>.
/// </summary>
public sealed class ClusterHandle : IDisposable
{
    private readonly SafeClusterHandle _handle;
    private readonly object _stopLock = new();
    private bool _disposed;

    internal ClusterHandle(
        SafeClusterHandle handle,
        string apiServerUrl,
        string kubeconfigYaml,
        string caCertPem)
    {
        _handle = handle;
        ApiServerUrl = apiServerUrl;
        KubeconfigYaml = kubeconfigYaml;
        CaCertPem = caCertPem;
    }

    /// <summary>
    /// HTTPS base URL of the API server (for example <c>https://127.0.0.1:54321</c>).
    /// </summary>
    public string ApiServerUrl { get; }

    /// <summary>
    /// Self-contained admin kubeconfig YAML targeting this cluster.
    /// </summary>
    public string KubeconfigYaml { get; }

    /// <summary>
    /// Cluster root CA certificate in PEM format.
    /// </summary>
    public string CaCertPem { get; }

    /// <summary>
    /// Stops the embedded cluster and releases its runtime resources. Calling this multiple times is idempotent.
    /// </summary>
    public void Stop()
    {
        lock (_stopLock)
        {
            if (_disposed || _handle.IsInvalid || _handle.IsClosed)
            {
                return;
            }

            int rc = NativeMethods.ryd_sdk_cluster_stop(_handle, out IntPtr errorPtr);
            if (rc != 0)
            {
                string message = RydSdk.TakeNativeString(errorPtr) ?? "failed to stop embedded ryd cluster";
                throw new RydSdkException(message);
            }

            if (errorPtr != IntPtr.Zero)
            {
                NativeMethods.ryd_sdk_string_free(errorPtr);
            }
        }
    }

    /// <summary>
    /// Stops the cluster (if still running) and frees the underlying native handle.
    /// </summary>
    public void Dispose()
    {
        lock (_stopLock)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (!_handle.IsInvalid && !_handle.IsClosed)
                {
                    int rc = NativeMethods.ryd_sdk_cluster_stop(_handle, out IntPtr errorPtr);
                    if (errorPtr != IntPtr.Zero)
                    {
                        NativeMethods.ryd_sdk_string_free(errorPtr);
                    }
                    _ = rc;
                }
            }
            finally
            {
                _disposed = true;
                _handle.Dispose();
            }
        }
    }
}

internal sealed class SafeClusterHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public SafeClusterHandle(IntPtr preexistingHandle)
        : base(ownsHandle: true)
    {
        SetHandle(preexistingHandle);
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.ryd_sdk_cluster_free(handle);
        return true;
    }
}

internal static class NativeMethods
{
    private const string LibraryName = "ryd_sdk";

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr ryd_sdk_start_cluster(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? dataDir,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? bindAddress,
        ushort port,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? clusterName,
        uint mode,
        out IntPtr outError);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr ryd_sdk_cluster_api_server_url(SafeClusterHandle handle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr ryd_sdk_cluster_kubeconfig_yaml(SafeClusterHandle handle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr ryd_sdk_cluster_ca_cert_pem(SafeClusterHandle handle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ryd_sdk_cluster_stop(SafeClusterHandle handle, out IntPtr outError);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void ryd_sdk_cluster_free(IntPtr handle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void ryd_sdk_string_free(IntPtr ptr);
}
