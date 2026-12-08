// Apple's aerial video host, sylvan.apple.com, sends every plain-HTTP request on to HTTPS, and its certificate chain
// ends at "Apple Root CA", which Windows doesn't ship as trusted. Without help every Apple clip fails with "The remote
// certificate is invalid". This trusts Apple's root (bundled below, SHA-1 611E5B66...6C60, valid to 2035) for that
// one host only, and only for a chain that is otherwise sound: right name, server-auth use, not revoked. Every other
// host keeps Windows' own checks unchanged.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MacDock
{
    static class AerialTrust
    {
        const string Host = "sylvan.apple.com";
        const string RootThumb = "611E5B662C593A08FF58D14AE22452D198DF6C60";

        // https://www.apple.com/appleca/AppleIncRootCertificate.cer (public; SHA-256 B0B1730E...1001F024)
        static readonly Lazy<X509Certificate2> root = new Lazy<X509Certificate2>(() => new X509Certificate2(Convert.FromBase64String(
            "MIIEuzCCA6OgAwIBAgIBAjANBgkqhkiG9w0BAQUFADBiMQswCQYDVQQGEwJVUzETMBEGA1UEChMKQXBwbGUgSW5jLjEmMCQGA1UE" +
            "CxMdQXBwbGUgQ2VydGlmaWNhdGlvbiBBdXRob3JpdHkxFjAUBgNVBAMTDUFwcGxlIFJvb3QgQ0EwHhcNMDYwNDI1MjE0MDM2WhcN" +
            "MzUwMjA5MjE0MDM2WjBiMQswCQYDVQQGEwJVUzETMBEGA1UEChMKQXBwbGUgSW5jLjEmMCQGA1UECxMdQXBwbGUgQ2VydGlmaWNh" +
            "dGlvbiBBdXRob3JpdHkxFjAUBgNVBAMTDUFwcGxlIFJvb3QgQ0EwggEiMA0GCSqGSIb3DQEBAQUAA4IBDwAwggEKAoIBAQDkkakJ" +
            "H5HbHkdQ6wXtXnmELes2oldMVeyLGYne+Uts9QerIjAC6Bg++FAJ039BqJj50cpmnCRrEdCju+QbKsMflZ56DKRHi1vUFjczy8QP" +
            "Tc4UadHJGXL1XQ7Vf1+b8iUDulWPTV0N8WQ1IxVLFVkds5T39pyez1C6wVhQZ48ItCD3y6wsIG9wtj8BMIy3Q88PnT3zK0koGsj+" +
            "zrW5DtleHNbLPbU6rfQPDgCSC7EhFi501TwN22IWq6NxkkdTVcGvL0Gz+PvjcM3mo0xFfh9Ma1CWQYnEdGILEINBhzOKgbEwWOxa" +
            "BDKMaLOPHd5lc/9nXmW8Sdh2nzMUZaF3lMktAgMBAAGjggF6MIIBdjAOBgNVHQ8BAf8EBAMCAQYwDwYDVR0TAQH/BAUwAwEB/zAd" +
            "BgNVHQ4EFgQUK9BpR5R2Cf70a40uQKb3R01/CF4wHwYDVR0jBBgwFoAUK9BpR5R2Cf70a40uQKb3R01/CF4wggERBgNVHSAEggEI" +
            "MIIBBDCCAQAGCSqGSIb3Y2QFATCB8jAqBggrBgEFBQcCARYeaHR0cHM6Ly93d3cuYXBwbGUuY29tL2FwcGxlY2EvMIHDBggrBgEF" +
            "BQcCAjCBthqBs1JlbGlhbmNlIG9uIHRoaXMgY2VydGlmaWNhdGUgYnkgYW55IHBhcnR5IGFzc3VtZXMgYWNjZXB0YW5jZSBvZiB0" +
            "aGUgdGhlbiBhcHBsaWNhYmxlIHN0YW5kYXJkIHRlcm1zIGFuZCBjb25kaXRpb25zIG9mIHVzZSwgY2VydGlmaWNhdGUgcG9saWN5" +
            "IGFuZCBjZXJ0aWZpY2F0aW9uIHByYWN0aWNlIHN0YXRlbWVudHMuMA0GCSqGSIb3DQEBBQUAA4IBAQBcNplMLXi37Yyb3PN3m/J2" +
            "0ncwT8EfhYOFG5k9RzfyqZtAjizUsZAS2L70c5vu0mQPy3lPNNiiPvl4/2vIB+x9OYOLUyDTOMSxv5pPCmv/K/xZpwUJfBdAVhEe" +
            "dNO3iyM7R6PVbyTi69G3cN8PReEnyvFteO3ntRcXqNx+IjXKJdXZD9Zr1KIkIxH3oayPc4FgxhtbCS+SsvhESPBgOJ4V9T0mZyCK" +
            "M2r3DYLP3uujL/lTaltkwGMzd/c6ByxW69oPIQ7aunMZT7XZNn/Bh1XZp5m5MkL72NVxnn6hUrcbvZNCJBIqxw8dtk2cXmPIS4AX" +
            "UKqK1drk/NAJBzewdXUh")));

        public static HttpMessageHandler Handler()
        {
            return new WebRequestHandler { ServerCertificateValidationCallback = Check };
        }

        static bool Check(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors)
        {
            if (errors == SslPolicyErrors.None) return true;
            if (errors != SslPolicyErrors.RemoteCertificateChainErrors || cert == null) return false; // wrong name or no certificate: never
            var request = sender as HttpWebRequest;
            if (request == null || !string.Equals(request.Address.Host, Host, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                using (var own = new X509Chain())
                {
                    own.ChainPolicy.ExtraStore.Add(root.Value);
                    if (chain != null) foreach (X509ChainElement e in chain.ChainElements) own.ChainPolicy.ExtraStore.Add(e.Certificate);
                    own.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
                    own.ChainPolicy.RevocationMode = X509RevocationMode.Online;
                    own.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1")); // server authentication
                    own.Build(new X509Certificate2(cert));
                    var els = own.ChainElements;
                    if (els.Count < 2 || els[els.Count - 1].Certificate.Thumbprint != RootThumb) return false;
                    foreach (X509ChainStatus s in own.ChainStatus)
                        if (s.Status != X509ChainStatusFlags.UntrustedRoot && s.Status != X509ChainStatusFlags.RevocationStatusUnknown
                            && s.Status != X509ChainStatusFlags.OfflineRevocation) return false;
                    return true;
                }
            }
            catch (Exception ex) { Program.Log("Aerial certificate check failed: " + ex.Message); return false; }
        }
    }
}
