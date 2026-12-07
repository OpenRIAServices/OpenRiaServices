using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using OpenRiaServices.Client.DomainClients;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nerdbank.MessagePack;

namespace OpenRiaServices.Client.Test
{
    [TestClass()]
    public static class Main
    {
        private static Process s_aspNetCoreSite;

        [AssemblyInitialize()]
        public static void AssemblyInit(TestContext context)
        {
            Thread.CurrentThread.CurrentUICulture
                = Thread.CurrentThread.CurrentCulture
                    = new System.Globalization.CultureInfo("en-US");

            StartWebServer();

            var clientHandler = new HttpClientHandler()
            {
                CookieContainer = new CookieContainer(),
                UseCookies = true,
                AutomaticDecompression = DecompressionMethods.Deflate | DecompressionMethods.GZip,
            };

            // Map enpoint names from WCF format to "FullName" format
            // We do this since all DomainContext were generated usign old WCF format
            Func<Uri, HttpClient> httpClientFactory = uri =>
            {
                HttpClient httpClient = new HttpClient(clientHandler, disposeHandler: false);

                // Remove ".svc/binary" from the URI
                const string toRemove = ".svc/binary/";
                string uriString = uri.AbsoluteUri;

                if (uriString.EndsWith(toRemove, StringComparison.Ordinal))
                {
                    uri = new Uri(uriString.Remove(uriString.Length - toRemove.Length));
                }

                httpClient.BaseAddress = uri;
                return httpClient;
            };

#if !VBTests
            var msgPackSerializer = new MessagePackSerializer()
            {
                Converters = [
                        new AspNetCoreWebsite.MessagePack.XElementConverter()
                    ],
                ComparerProvider = new CustomComparerProvider()
            };

            var messagePack = new MessagePackHttpDomainClientFactory(TestURIs.RootURI, httpClientFactory, msgPackSerializer)
            {
                UseQueryHttpMethod = true,
                RequiresSecureEndpoint = false,
            };
#endif
            var binary = new BinaryHttpDomainClientFactory(TestURIs.RootURI, httpClientFactory)
            {
                UseQueryHttpMethod = true,
                RequiresSecureEndpoint = false,
            };
            var xml = new XmlHttpDomainClientFactory(TestURIs.RootURI, httpClientFactory) { RequiresSecureEndpoint = false };


#if NET10_0 && !VBTests
            DomainContext.DomainClientFactory = messagePack;
#else
            DomainContext.DomainClientFactory = binary;
#endif
            // DomainContext.DomainClientFactory = new XmlHttpDomainClientFactory(TestURIs.RootURI, httpClientFactory);
        }

        [AssemblyCleanup]
        public static void AssemblyCleanup()
        {
#if !VBTests
            // make sure our test database is removed on the server after all unit tests
            // have been run
            ((IDisposable)UpdateTests.TestDatabase).Dispose();
#endif
            s_aspNetCoreSite?.Kill();
        }

        [SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "CI build running on windows (or linux)")]
        private static void StartWebServer([CallerFilePath] string filePath = null)
        {
            const string ProcessName = "AspNetCoreWebsite";
            string projectPath = Path.GetDirectoryName(filePath);

#if DEBUG
            string configuration = "Debug";
#else
            string configuration = "Release";
#endif

#if NET10_0
            string targetFramework = "net10.0";
#else
            string targetFramework = "net11.0";
#endif

            string webSitePath = Path.GetFullPath(Path.Join(projectPath, @$"../AspNetCoreWebsite/bin/{configuration}/{targetFramework}/"));
            string processPath = webSitePath + ProcessName + ".exe";

            if (!Directory.Exists(webSitePath))
                throw new FileNotFoundException($"Website not found at {webSitePath}");

            if (!File.Exists(processPath))
                throw new FileNotFoundException($"AspNetCore website not found at {processPath}");

            using HttpClient httpClient = new HttpClient();

            // Check whether a webserver is already listening on the expected address instead of just looking for
            // a process with the expected name. Each target framework uses a dedicated port, and the test modules
            // for the different target frameworks can run in parallel, so a running "AspNetCoreWebsite" process
            // does not mean that *our* webserver is running.
            if (IsWebServerRunning(httpClient))
            {
                Console.WriteLine("AssemblyInitialize: Webserver was already listening on {0}, not starting anything", TestURIs.RootURI);
                return;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = processPath,
                UseShellExecute = false,
                WorkingDirectory = Path.GetFullPath(Path.Join(projectPath, @"../AspNetCoreWebsite/")),
#if NET11_0_OR_GREATER
                KillOnParentExit = true,
#endif
            };
            startInfo.ArgumentList.Add("--urls");
            startInfo.ArgumentList.Add(TestURIs.RootURI.ToString());
            startInfo.EnvironmentVariables.Add("ASPNETCORE_ENVIRONMENT", "Development");
            s_aspNetCoreSite = Process.Start(startInfo);

            Console.WriteLine("AssemblyInitialize: Started webserver with PID {0}", s_aspNetCoreSite.Id);

            // Wait for a successfull (GET "/") to succeed so we know webserver has started
            Stopwatch stopwatch = Stopwatch.StartNew();
            do
            {
                if (IsWebServerRunning(httpClient))
                {
                    Console.WriteLine("AssemblyInitialize: Webserver started");
                    return;
                }

                if (s_aspNetCoreSite?.HasExited == true)
                    throw new Exception("Website stopped");

                Thread.Sleep(TimeSpan.FromSeconds(1));
            } while (stopwatch.Elapsed <= TimeSpan.FromMinutes(1));

            throw new TimeoutException("webserver did not respond to '/' in 1 minute");
        }

        /// <summary>
        /// Determines if a webserver responds successfully to a GET of <see cref="TestURIs.RootURI"/>.
        /// </summary>
        private static bool IsWebServerRunning(HttpClient httpClient)
        {
            try
            {
                var res = httpClient.GetAsync(TestURIs.RootURI).GetAwaiter().GetResult();
                return res.IsSuccessStatusCode;
            }
            catch (Exception)
            {
                // Ignore error, webserver is not running (yet)
                return false;
            }
        }
    }
}
