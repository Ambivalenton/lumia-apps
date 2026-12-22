using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Prng;
using Org.BouncyCastle.Crypto.Tls;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace Lotse.Core
{
    public class CertificateException : IOException
    {
        public CertificateException(string message) : base(message) { }
    }

    /// <summary>The certificate authorities the browser trusts, independent of the outdated list in the phone.</summary>
    public class RootStore
    {
        readonly Dictionary<string, List<byte[]>> bySubject = new Dictionary<string, List<byte[]>>();
        public int Count { get; private set; }

        /// <summary>Format: PEM blocks. Certificates are only parsed fully when a site needs them.</summary>
        public void AddPem(string pem)
        {
            const string begin = "-----BEGIN CERTIFICATE-----", end = "-----END CERTIFICATE-----";
            int at = 0;
            while ((at = pem.IndexOf(begin, at, StringComparison.Ordinal)) >= 0)
            {
                int stop = pem.IndexOf(end, at, StringComparison.Ordinal);
                if (stop < 0) break;
                at += begin.Length;
                byte[] der = Convert.FromBase64String(pem.Substring(at, stop - at).Replace("\r", "").Replace("\n", ""));
                at = stop;
                string key = Key(X509CertificateStructure.GetInstance(Asn1Object.FromByteArray(der)).Subject);
                List<byte[]> list;
                if (!bySubject.TryGetValue(key, out list)) bySubject[key] = list = new List<byte[]>();
                list.Add(der);
                Count++;
            }
        }

        static string Key(X509Name name) { return Convert.ToBase64String(name.GetEncoded()); }

        static X509Certificate Parse(byte[] der) { return new X509CertificateParser().ReadCertificate(der); }

        static bool Signed(X509Certificate cert, X509Certificate issuer)
        {
            try { cert.Verify(issuer.GetPublicKey()); return true; }
            catch (Exception) { return false; }
        }

        static void CheckDates(X509Certificate cert, DateTime now)
        {
            if (now < cert.NotBefore || now > cert.NotAfter)
                throw new CertificateException("Das Zertifikat ist abgelaufen oder noch nicht gültig. Stimmt das Datum am Handy?");
        }

        /// <summary>Throws when the chain does not lead to a trusted authority or does not belong to the host.</summary>
        public void Verify(IList<byte[]> chain, string host, DateTime now)
        {
            if (chain.Count == 0) throw new CertificateException("Der Server hat kein Zertifikat geschickt.");
            var pool = new List<X509Certificate>();
            foreach (var der in chain) pool.Add(Parse(der));
            var leaf = pool[0];
            CheckDates(leaf, now);
            if (!MatchesHost(leaf, host))
                throw new CertificateException("Das Zertifikat gehört nicht zu " + host + ".");
            var usage = leaf.GetExtendedKeyUsage();
            if (usage != null && !usage.Contains("1.3.6.1.5.5.7.3.1") && !usage.Contains("2.5.29.37.0"))
                throw new CertificateException("Das Zertifikat ist nicht für Webserver bestimmt.");
            if (!Reaches(leaf, pool, now, 0))
                throw new CertificateException("Das Zertifikat von " + host + " stammt von keiner bekannten Stelle.");
        }

        bool Reaches(X509Certificate cert, List<X509Certificate> pool, DateTime now, int depth)
        {
            if (depth > 6) return false;
            List<byte[]> roots;
            if (bySubject.TryGetValue(Key(cert.IssuerDN), out roots))
                foreach (var der in roots)
                {
                    var root = Parse(der);
                    if (now <= root.NotAfter && Signed(cert, root)) return true;
                }
            foreach (var next in pool)
            {
                if (ReferenceEquals(next, cert) || !next.SubjectDN.Equivalent(cert.IssuerDN)) continue;
                int pathLength = next.GetBasicConstraints();
                if (pathLength < 0 || pathLength < depth) continue;
                var keyUsage = next.GetKeyUsage();
                if (keyUsage != null && !keyUsage[5]) continue;
                if (now < next.NotBefore || now > next.NotAfter) continue;
                if (Signed(cert, next) && Reaches(next, pool, now, depth + 1)) return true;
            }
            return false;
        }

        static bool MatchesHost(X509Certificate cert, string host)
        {
            host = host.ToLowerInvariant();
            var names = cert.GetSubjectAlternativeNames();
            if (names == null) return false;
            foreach (IList entry in names)
            {
                string value = entry[1] as string;
                if (value == null) continue;
                value = value.ToLowerInvariant();
                int type = Convert.ToInt32(entry[0]);
                if (type == GeneralName.IPAddress && value == host) return true;
                if (type != GeneralName.DnsName) continue;
                if (value == host) return true;
                if (value.StartsWith("*."))
                {
                    int dot = host.IndexOf('.');
                    if (dot > 0 && host.Substring(dot) == value.Substring(1)) return true;
                }
            }
            return false;
        }
    }

    /// <summary>TLS 1.2 with current cipher suites, because the phone's own list is no longer accepted everywhere.</summary>
    public class Tls
    {
        readonly RootStore roots;
        readonly SecureRandom random;
        readonly object gate = new object();
        readonly Dictionary<string, TlsSession> sessions = new Dictionary<string, TlsSession>();

        public Tls(RootStore roots, IPlatform platform)
        {
            this.roots = roots;
            var generator = new DigestRandomGenerator(new Sha256Digest());
            generator.AddSeedMaterial(platform.RandomBytes(64));
            random = new SecureRandom(generator);
        }

        public Stream Wrap(Stream raw, string host)
        {
            TlsSession session;
            lock (gate) sessions.TryGetValue(host, out session);
            var protocol = new TlsClientProtocol(raw, random);
            var client = new Client(this, host, session);
            try { protocol.Connect(client); }
            catch (Exception e)
            {
                lock (gate) sessions.Remove(host);
                if (client.Failure != null) throw client.Failure;
                throw new IOException("Verschlüsselte Verbindung zu " + host + " fehlgeschlagen: " + e.Message, e);
            }
            return protocol.Stream;
        }

        class Client : DefaultTlsClient
        {
            readonly Tls owner;
            readonly string host;
            readonly TlsSession session;
            public CertificateException Failure;

            public Client(Tls owner, string host, TlsSession session) { this.owner = owner; this.host = host; this.session = session; }

            public override ProtocolVersion MinimumVersion { get { return ProtocolVersion.TLSv12; } }
            public override TlsSession GetSessionToResume() { return session; }

            public override int[] GetCipherSuites()
            {
                return new[]
                {
                    CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256, CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                    CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384, CipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                    CipherSuite.DRAFT_TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256, CipherSuite.DRAFT_TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256,
                    CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA256, CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA,
                    CipherSuite.TLS_RSA_WITH_AES_128_GCM_SHA256
                };
            }

            public override IDictionary GetClientExtensions()
            {
                var extensions = TlsExtensionsUtilities.EnsureExtensionsInitialised(base.GetClientExtensions());
                bool address = true;
                foreach (char c in host) if (!(char.IsDigit(c) || c == '.' || c == ':')) address = false;
                if (!address)
                    TlsExtensionsUtilities.AddServerNameExtension(extensions,
                        new ServerNameList(new List<ServerName> { new ServerName(NameType.host_name, host) }));
                return extensions;
            }

            public override TlsAuthentication GetAuthentication() { return new Authentication(this); }

            public override void NotifyHandshakeComplete()
            {
                base.NotifyHandshakeComplete();
                var resumable = mContext.ResumableSession;
                if (resumable != null) lock (owner.gate) owner.sessions[host] = resumable;
            }

            class Authentication : TlsAuthentication
            {
                readonly Client client;
                public Authentication(Client client) { this.client = client; }

                public void NotifyServerCertificate(Certificate certificate)
                {
                    var chain = new List<byte[]>();
                    foreach (var entry in certificate.GetCertificateList()) chain.Add(entry.GetEncoded());
                    try { client.owner.roots.Verify(chain, client.host, DateTime.UtcNow); }
                    catch (CertificateException e)
                    {
                        client.Failure = e;
                        throw new TlsFatalAlert(AlertDescription.bad_certificate, e);
                    }
                    catch (Exception e)
                    {
                        client.Failure = new CertificateException("Das Zertifikat ist nicht lesbar: " + e.Message);
                        throw new TlsFatalAlert(AlertDescription.bad_certificate, e);
                    }
                }

                public TlsCredentials GetClientCredentials(CertificateRequest request) { return null; }
            }
        }
    }
}
