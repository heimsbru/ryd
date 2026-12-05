using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Xunit;

namespace Ryd.Sdk.Tests;

public sealed class RydSdkTests
{
    [Fact]
    public async Task StartClusterServesTlsAndStopsIdempotently()
    {
        ClusterConfig config = RydSdk.DefaultClusterConfig();
        Assert.Equal(ClusterMode.ControlPlane, config.Mode);

        using ClusterHandle cluster = RydSdk.StartCluster(config);

        Assert.StartsWith("https://", cluster.ApiServerUrl, StringComparison.Ordinal);
        Assert.Contains("clusters:", cluster.KubeconfigYaml, StringComparison.Ordinal);
        Assert.Contains(cluster.ApiServerUrl, cluster.KubeconfigYaml, StringComparison.Ordinal);
        Assert.Contains("BEGIN CERTIFICATE", cluster.CaCertPem, StringComparison.Ordinal);

        using X509Certificate2 caCert = X509Certificate2.CreateFromPem(cluster.CaCertPem);
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, sslPolicyErrors) =>
            {
                if (cert is null)
                {
                    return false;
                }

                if ((sslPolicyErrors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
                {
                    return false;
                }

                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(caCert);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

                using var serverCert = new X509Certificate2(cert);
                return chain.Build(serverCert);
            },
        };

        using var httpClient = new HttpClient(handler);
        using HttpResponseMessage response = await httpClient.GetAsync($"{cluster.ApiServerUrl}/readyz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        cluster.Stop();
        cluster.Stop();
        cluster.Dispose();
    }
}
