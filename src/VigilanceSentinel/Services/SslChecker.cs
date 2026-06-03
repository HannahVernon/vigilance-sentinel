using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class SslChecker
{
    public async Task<CheckResult> CheckAsync(string siteName, SslConfig config)
    {
        var result = new CheckResult
        {
            SiteName = siteName,
            CheckType = "ssl_expiry"
        };

        if (!config.Enabled)
        {
            result.Success = true;
            result.Message = "SSL check disabled in config";
            return result;
        }

        X509Certificate2? certificate = null;
        try
        {
            var uri = new Uri(config.Url);
            var host = uri.Host;
            var port = uri.Port > 0 ? uri.Port : 443;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(config.ExpiryWarningDays > 0 ? 30 : 30));
            using var tcpClient = new TcpClient();
            await tcpClient.ConnectAsync(host, port, cts.Token);

            /* Validation callback intentionally returns true because this check
               inspects the certificate for expiry, not for chain trust.  The
               application never sends credentials over this connection. */
            using var sslStream = new SslStream(
                tcpClient.GetStream(),
                leaveInnerStreamOpen: false,
                (sender, cert, chain, errors) =>
                {
                    if (cert != null)
                    {
                        certificate = new X509Certificate2(cert);
                    }
                    return true;
                });

            var sslOptions = new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            };
            await sslStream.AuthenticateAsClientAsync(sslOptions, cts.Token);

            if (certificate == null)
            {
                result.Success = false;
                result.Message = "TLS handshake completed but no certificate was presented";
                return result;
            }

            var expiryDate = certificate.NotAfter;
            var daysUntilExpiry = (expiryDate - DateTime.UtcNow).Days;

            if (daysUntilExpiry <= 0)
            {
                result.Success = false;
                result.Message = $"SSL certificate expired on {expiryDate:yyyy-MM-dd} ({Math.Abs(daysUntilExpiry)} days ago)";
            }
            else if (daysUntilExpiry <= config.ExpiryWarningDays)
            {
                result.Success = false;
                result.Message = $"SSL certificate expires on {expiryDate:yyyy-MM-dd} ({daysUntilExpiry} days remaining, threshold is {config.ExpiryWarningDays})";
            }
            else
            {
                result.Success = true;
                result.Message = $"SSL certificate valid until {expiryDate:yyyy-MM-dd} ({daysUntilExpiry} days remaining)";
            }
        }
        catch (OperationCanceledException)
        {
            result.Success = false;
            result.Message = "SSL check timed out";
        }
        catch (SocketException ex)
        {
            result.Success = false;
            result.Message = $"SSL check connection failed: {ex.Message}";
        }
        catch (IOException ex)
        {
            result.Success = false;
            result.Message = $"SSL check I/O error: {ex.Message}";
        }
        catch (AuthenticationException ex)
        {
            result.Success = false;
            result.Message = $"TLS handshake failed: {ex.Message}";
        }
        finally
        {
            certificate?.Dispose();
        }

        return result;
    }
}
