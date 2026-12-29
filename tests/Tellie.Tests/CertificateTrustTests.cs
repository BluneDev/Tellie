using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Tellie.Core.Models;
using Tellie.Core.Net;

namespace Tellie.Tests;

/// <summary>A playlist can be told to accept its server's own certificate; every other server is still checked.</summary>
public class CertificateTrustTests
{
    [Fact]
    public async Task A_self_signed_certificate_is_accepted_only_for_a_host_that_was_allowed()
    {
        using var server = new SelfSignedServer();
        using var http = new HttpClient(CertificateTrust.Apply(new SocketsHttpHandler())) { Timeout = TimeSpan.FromSeconds(20) };

        CertificateTrust.Set(this, new[] { "https://elsewhere.example/get.php" });
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync(server.Url));

        CertificateTrust.Set(this, new[] { server.Url });
        Assert.Equal("ok", await http.GetStringAsync(server.Url));
        CertificateTrust.Set(this, Array.Empty<string>());
    }

    [Fact]
    public async Task The_playlists_that_allow_it_say_which_hosts_those_are()
    {
        using var f = new Fixture();
        var id = await f.Providers.SaveAsync(new Provider { Name = "Own", Type = ProviderType.M3u, Url = "https://own.example:8443/list.m3u", EpgUrls = "https://guide.example/x.xml", AllowSelfSigned = true });
        await f.Providers.SaveAsync(new Provider { Name = "Other", Type = ProviderType.M3u, Url = "https://other.example/list.m3u" });

        Assert.True((await f.Providers.GetAsync(id))!.AllowSelfSigned);
        Assert.True(CertificateTrust.Allows("own.example"));
        Assert.True(CertificateTrust.Allows("guide.example"));
        Assert.False(CertificateTrust.Allows("other.example"));

        await f.Providers.DeleteAsync(id);
        Assert.False(CertificateTrust.Allows("own.example"));
    }
}

/// <summary>An HTTPS server on this machine with a certificate nobody signed, answering "ok".</summary>
internal sealed class SelfSignedServer : IDisposable
{
    private readonly byte[] _body;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 _certificate;
    public string Url { get; }

    public SelfSignedServer(byte[]? body = null)
    {
        _body = body ?? "ok"u8.ToArray();
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Windows will not serve with a key that only lives in memory.
        _certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        _listener.Start();
        Url = $"https://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
        _ = ServeAsync();
    }

    private async Task ServeAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return; }
            try
            {
                using (client)
                await using (var tls = new SslStream(client.GetStream()))
                {
                    await tls.AuthenticateAsServerAsync(_certificate);
                    await tls.ReadAsync(new byte[4096]);
                    await tls.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {_body.Length}\r\nConnection: close\r\n\r\n"));
                    await tls.WriteAsync(_body);
                }
            }
            catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException) { } // the client refused the certificate
        }
    }

    public void Dispose() { _listener.Stop(); _certificate.Dispose(); }
}
