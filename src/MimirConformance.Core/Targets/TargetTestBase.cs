/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Vanaheimr Mimir Conformance Tests <https://www.github.com/Vanaheimr/MimirConformanceTests>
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

#region Usings

using System.Net;
using System.Text.Json;

using NUnit.Framework;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// One target per fixture and target name: every concrete fixture carries
    /// [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))],
    /// so each test runs once per selected target and the target's name is in
    /// the test name.
    /// </summary>
    public abstract class TargetTestBase(String TargetName)
    {

        protected String        TargetName  { get; } = TargetName;
        protected IMimirTarget  Target      { get; private set; } = null!;

        protected static ScenarioLogin Alice  => Scenario.Alice;
        protected static ScenarioLogin Bob    => Scenario.Bob;
        protected static ScenarioLogin Carol  => Scenario.Carol;

        /// <summary>
        /// Whether each test gets a target of its own - for tests that change
        /// the world (grants, passwords) or count wrong passwords.
        /// </summary>
        protected virtual Boolean TargetPerTest => false;

        /// <summary>
        /// Whether the targets in this process serve SSH, too (mimir-cli always does).
        /// </summary>
        protected virtual Boolean WithSsh => false;

        [OneTimeSetUp]
        public async Task StartFixtureTarget()
        {
            if (!TargetPerTest)
                Target = await MimirTargets.Start(TargetName, WithSsh: WithSsh);
        }

        [OneTimeTearDown]
        public async Task StopFixtureTarget()
        {
            if (!TargetPerTest && Target is not null)
                await Target.DisposeAsync();
        }

        [SetUp]
        public async Task StartTestTarget()
        {
            if (TargetPerTest)
                Target = await MimirTargets.Start(TargetName, WithSsh: WithSsh);
        }

        [TearDown]
        public async Task StopTestTarget()
        {
            if (TargetPerTest && Target is not null)
                await Target.DisposeAsync();
        }


        /// <summary>
        /// Ignore the test on a target that lacks a feature.
        /// </summary>
        protected void Require(TargetFeatures Features)
        {
            if (!Target.Features.HasFlag(Features))
                Assert.Ignore($"Target '{Target.Name}' does not offer {Features}.");
        }

        /// <summary>
        /// A name no other test uses, so tests on one target do not meet.
        /// </summary>
        protected static String Unique(String Stem, String Extension = ".txt")
            => $"{Stem}-{Guid.NewGuid().ToString("N")[..10]}{Extension}";

        /// <summary>
        /// A client signed in through POST session, with its cookie jar.
        /// </summary>
        protected async Task<(HttpClient Client, CookieContainer Cookies)> SignIn(ScenarioLogin Login)
        {

            var cookies = new CookieContainer();
            var client  = Target.CreateClient(cookies);

            using var response = await client.PostJson(MimirApi.Session, new { login = Login.Login, password = Login.Password });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"POST session as {Login.Login}");

            return (client, cookies);

        }

        /// <summary>
        /// Mimir README, "The HTTP API": errors are {"error": "...", "message": "..."}.
        /// </summary>
        protected static async Task<String> ErrorOf(HttpResponseMessage Response)
        {

            var text = await Response.Content.ReadAsStringAsync();

            try
            {

                using var json = JsonDocument.Parse(text);

                Assert.That(json.RootElement.TryGetProperty("error",   out var error)   && error.ValueKind   == JsonValueKind.String, Is.True, "an error body has a string 'error': " + text);
                Assert.That(json.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String, Is.True, "an error body has a string 'message': " + text);

                return error.GetString()!;

            }
            catch (JsonException)
            {
                Assert.Fail($"{(Int32) Response.StatusCode} without a JSON error body: '{text}'");
                return "";
            }

        }

        protected static Int32 Code(HttpResponseMessage Response)
            => (Int32) Response.StatusCode;

    }

}
