/*
 * Copyright 2026 Philterd, LLC
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using System.Net;
using System.Net.Sockets;
using System.Text;
using LiteDB;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using PhilterData;
using PhilterDesktop.PolicyEditing;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.Tests
{
    /// <summary>A policy can name servers, but redacting with it never contacts one.</summary>
    public sealed class OnDevicePolicyTests : IDisposable
    {
        private const string Ssn = "123-45-6789";
        private readonly string _dir = Directory.CreateTempSubdirectory("ondevice-").FullName;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _server;
        private int _requests;

        public OnDevicePolicyTests()
        {
            _listener.Start();
            _server = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                        Interlocked.Increment(ref _requests);
                        NetworkStream stream = client.GetStream();
                        _ = await stream.ReadAsync(new byte[65536], _stop.Token);
                        const string body = "{\"response\":\"FAKE\"}";
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(
                            $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"), _stop.Token);
                    }
                }
                catch (Exception) { /* stopped */ }
            });
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _server.Wait(TimeSpan.FromSeconds(5));
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        private string Json(string fallback = ",\"fallbackStrategy\":\"REDACT\"") =>
            "{\"generators\":{\"fakes\":{\"type\":\"ollama\",\"endpoint\":\"" + Address + "\",\"model\":\"m\",\"prompt\":\"{{token}}\",\"timeoutMs\":3000}}," +
            "\"identifiers\":{\"ssn\":{\"ssnFilterStrategies\":[{\"strategy\":\"MAP_REPLACE\",\"generator\":\"fakes\",\"mappings\":{\"x\":\"y\"}" + fallback + "}]}," +
            "\"pheyes\":[{\"phEyeConfiguration\":{\"endpoint\":\"" + Address + "\",\"bearerToken\":\"secret\",\"labels\":[\"name\"]}}]}}";

        private string CreateSource(string fileType)
        {
            string path = Path.Combine(_dir, "in" + fileType), text = "SSN " + Ssn;
            switch (fileType)
            {
                case ".docx": WordDocs.CreateWithSmartArt(path, WordDocs.AParagraph(text), text); break;
                case ".xlsx": SpreadsheetTestHelper.CreateXlsxWithLegacyComment(path, new[] { new string?[] { text } }, "A1", text); break;
                case ".pdf": File.WriteAllBytes(path, MinimalPdf.PlainText(text)); break;
                case ".rtf": File.WriteAllText(path, @"{\rtf1\ansi " + text + "}"); break;
                case ".eml": File.WriteAllText(path, "From: a@example.com\r\nTo: b@example.com\r\nSubject: Hi\r\n\r\n" + text + "\r\n"); break;
                default: File.WriteAllText(path, text); break;
            }
            return path;
        }

        // Shows that the listener would notice: without the guard, the engine does contact both servers.
        [Fact]
        public void TheEngineAlone_ContactsTheServers()
        {
            PhileasPolicy generator = PolicyLoader.LoadForEditing(Json());
            generator.Identifiers.PhEyes = null;
            Assert.Contains("FAKE", new FilterService().Filter(generator, "c", 0, "SSN " + Ssn).FilteredText);
            Assert.Equal(1, _requests);

            PhileasPolicy remote = PolicyLoader.LoadForEditing(Json());
            remote.Generators = null;
            try { new FilterService().Filter(remote, "c", 0, "SSN " + Ssn); } catch (Exception) { /* not a real PhEye reply */ }
            Assert.Equal(2, _requests);
        }

        [Theory]
        [InlineData(".txt")]
        [InlineData(".csv")]
        [InlineData(".rtf")]
        [InlineData(".eml")]
        [InlineData(".docx")]
        [InlineData(".xlsx")]
        [InlineData(".pdf")]
        public async Task RedactingCheckingAndModifying_ContactNoServer(string fileType)
        {
            string source = CreateSource(fileType);
            // Loaded without the guard, so this shows the redaction code applies it as well.
            foreach (Func<PhileasPolicy> policy in new Func<PhileasPolicy>[] { () => PolicyLoader.Load(Json()), () => PolicyLoader.LoadForEditing(Json()) })
            {
                string output = Path.Combine(_dir, "out" + fileType), again = Path.Combine(_dir, "again" + fileType);
                List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(
                    source, output, policy(), "c", new SettingsEntity(), new FilterService(), false);
                Assert.Contains(spans, s => s.Text == Ssn && s.Replacement != "FAKE");
                Assert.NotEqual(VerificationStatus.Error, RedactionVerifier.Verify(output, policy(), "c", new FilterService(), sourcePath: source).Status);
                await RedactionService.ApplySpansAsync(source, again, fileType, false, spans, policy());
            }
            Assert.Equal(0, _requests);
        }

        [Theory]
        [InlineData(",\"fallbackStrategy\":\"REDACT\"")]
        [InlineData("")]
        public void StrategyWithAGenerator_StillRedacts(string fallback)
        {
            PhileasPolicy policy = PolicyLoader.Load(Json(fallback));
            PhEyeModel.Prepare(policy);
            Assert.DoesNotContain(Ssn, new FilterService().Filter(policy, "c", 0, "SSN " + Ssn).FilteredText);
            Assert.Equal(0, _requests);
        }

        [Fact]
        public void LoadedPolicyUsedWithoutPreparing_FailsInsteadOfSending()
        {
            Assert.Throws<IOException>(() => new FilterService().Filter(PolicyLoader.Load(Json()), "c", 0, "SSN " + Ssn));
            Assert.Throws<IOException>(() => new FilterService().Filter(PolicyLoader.Load(DefaultPolicy.Json()), "c", 0, "SSN " + Ssn));
            Assert.Equal(0, _requests);
        }

        [Fact]
        public void Ignored_ListsOnlySettingsThatNameAServer()
        {
            IReadOnlyList<string> ignored = OnDevicePolicy.Ignored(PolicyLoader.LoadForEditing(Json()));
            Assert.Equal(2, ignored.Count);
            Assert.All(ignored, i => Assert.Contains(Address, i));

            Assert.Empty(OnDevicePolicy.Ignored(PolicyLoader.LoadForEditing(DefaultPolicy.Json())));
            Assert.Empty(OnDevicePolicy.Ignored(PolicyLoader.LoadForEditing("{}")));
            var local = new PhEye { PhEyeConfiguration = new PhEyeConfiguration { ModelPath = @"C:\model", Endpoint = Address } };
            Assert.Empty(OnDevicePolicy.Ignored(new PhileasPolicy { Identifiers = new Identifiers { PhEyes = new List<PhEye> { local } } }));
        }

        [Fact]
        public void PolicyEditor_SaysWhatIsIgnored_WhenImporting_AndKeepsItInThePolicy()
        {
            string file = Path.Combine(_dir, "shared.json");
            File.WriteAllText(file, Json());
            var messages = new List<string>();
            string? saved = null;
            DpiLayoutTests.Sta(() =>
            {
                using var db = new LiteDatabase(Path.Combine(_dir, "data.db"));
                var policies = new PolicyRepository(db);
                policies.Insert(new PolicyEntity { Name = "default", Json = DefaultPolicy.Json() });
                using var form = new PolicyEditorForm(policies, new WatchedFolderRepository(db))
                {
                    StartPosition = FormStartPosition.Manual,
                    Location = new System.Drawing.Point(-32000, -32000),
                    ShowInTaskbar = false,
                    ShowIgnoredSettings = messages.Add
                };
                form.Show();
                Assert.Empty(messages); // the default policy names no server
                form.ImportFrom(file);
                saved = policies.FindByName("shared")?.Json;
                form.Close();
            });
            string message = Assert.Single(messages);
            Assert.Contains("\"fakes\"", message);
            Assert.Contains("PhEye server " + Address, message);
            Assert.Contains("generators", saved);
            Assert.Contains(Address, saved);
        }
    }
}
