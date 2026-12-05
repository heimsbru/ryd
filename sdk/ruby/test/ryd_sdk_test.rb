# frozen_string_literal: true

require "minitest/autorun"
require "net/http"
require "openssl"
require "uri"
require_relative "../lib/ryd"

class RydSdkTest < Minitest::Test
  def test_start_cluster_serves_tls_and_stops_idempotently
    cluster = RydSdk.start_cluster(RydSdk.default_cluster_config)
    api_server_url = cluster.api_server_url
    assert(
      api_server_url.start_with?("https://"),
      "Expected https:// api_server_url, got: #{api_server_url}"
    )

    kubeconfig_yaml = cluster.kubeconfig_yaml
    assert_includes(kubeconfig_yaml, api_server_url)

    ca_cert_pem = cluster.ca_cert_pem
    assert_includes(ca_cert_pem, "BEGIN CERTIFICATE")

    cert_store = OpenSSL::X509::Store.new
    cert_store.add_cert(OpenSSL::X509::Certificate.new(ca_cert_pem))

    uri = URI.join("#{api_server_url}/", "readyz")
    http = Net::HTTP.new(uri.host, uri.port)
    http.use_ssl = true
    http.verify_mode = OpenSSL::SSL::VERIFY_PEER
    http.cert_store = cert_store

    response = http.get(uri.request_uri)
    assert_equal(
      "200",
      response.code,
      "Expected HTTP 200 from /readyz over TLS, got #{response.code} (#{response.body})"
    )
  ensure
    if cluster
      cluster.stop
      cluster.stop
    end
  end
end
