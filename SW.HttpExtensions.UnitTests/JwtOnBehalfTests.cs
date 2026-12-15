using Microsoft.VisualStudio.TestTools.UnitTesting;
using SW.PrimitiveTypes;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace SW.HttpExtensions.UnitTests
{
    /// <summary>
    /// JwtOnBehalf marks the token it sends with a micro-service Actor claim. The mark belongs to that token: the
    /// request's own user must not gain it, or every later check of the same request would take them for a service.
    /// </summary>
    [TestClass]
    public class JwtOnBehalfTests
    {
        private const string Mark = "micro-service";

        private class TestOptions : ApiClientOptionsBase
        {
            public override string ConfigurationSection => "Test";
        }

        private class TestClient : ApiClientBase<TestOptions>
        {
            public TestClient(HttpClient httpClient, RequestContext requestContext, TestOptions options)
                : base(httpClient, requestContext, options) { }

            public Task Plain() => Builder.Jwt().Path("plain").AsApiResult<object>().GetAsync();
            public Task OnBehalf(string jwt = null) => Builder.JwtOnBehalf(jwt).Path("behalf").AsApiResult<object>().GetAsync();
        }

        private class TokenRecorder : HttpMessageHandler
        {
            public List<string> Sent { get; } = new List<string>();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Sent.Add(request.Headers.Authorization?.Parameter);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
                });
            }

            public List<Claim> Claims(int call) => new JwtSecurityTokenHandler().ReadJwtToken(Sent[call]).Claims.ToList();
            public int Marks(int call) => Claims(call).Count(c => c.Value == Mark);
        }

        private static (TestClient Client, TokenRecorder Recorder, ClaimsPrincipal User) Setup(params Claim[] extra)
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, "alice"), new Claim("Plan", "basic") }.Concat(extra), "Test"));
            var requestContext = new RequestContext();
            requestContext.Set(user);
            var options = new TestOptions
            {
                Token = new JwtTokenParameters { Issuer = "tests", Audience = "tests", Key = "a-key-for-tests-only-0123456789-0123456789" }
            };
            var recorder = new TokenRecorder();
            var client = new TestClient(new HttpClient(recorder) { BaseAddress = new System.Uri("https://api.example/") }, requestContext, options);
            return (client, recorder, user);
        }

        [TestMethod]
        public async Task The_token_sent_is_the_users_own_with_the_mark()
        {
            var (client, recorder, _) = Setup();

            await client.OnBehalf();

            Assert.AreEqual(1, recorder.Marks(0));
            Assert.IsTrue(recorder.Claims(0).Any(c => c.Value == "alice"));
            Assert.IsTrue(recorder.Claims(0).Any(c => c.Type == "Plan" && c.Value == "basic"));
        }

        [TestMethod]
        public async Task The_requests_own_user_is_not_marked()
        {
            var (client, _, user) = Setup();

            await client.OnBehalf();

            Assert.IsFalse(user.HasClaim(ClaimTypes.Actor, Mark));
            Assert.AreEqual(2, user.Claims.Count());
        }

        [TestMethod]
        public async Task A_plain_call_after_it_sends_no_mark()
        {
            var (client, recorder, _) = Setup();

            await client.OnBehalf();
            await client.Plain();

            Assert.AreEqual(0, recorder.Marks(1));
        }

        [TestMethod]
        public async Task Repeated_calls_and_a_caller_already_marked_send_the_mark_once()
        {
            var (client, recorder, user) = Setup(new Claim(ClaimTypes.Actor, Mark));

            await client.OnBehalf();
            await client.OnBehalf();

            Assert.AreEqual(1, recorder.Marks(0));
            Assert.AreEqual(1, recorder.Marks(1));
            Assert.AreEqual(3, user.Claims.Count());
        }

        [TestMethod]
        public async Task A_given_token_is_sent_as_is_and_marks_nobody()
        {
            var (client, recorder, user) = Setup();

            await client.OnBehalf("given-token");

            Assert.AreEqual("given-token", recorder.Sent[0]);
            Assert.IsFalse(user.HasClaim(ClaimTypes.Actor, Mark));
        }
    }
}
