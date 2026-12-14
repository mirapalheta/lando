using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lando.Alexa.Security.LWA;
using Lando.Alexa.SmartHome.Models.Authorization;
using Lando.Alexa.SmartHome.Models.Core;
using Lando.Alexa.SmartHome.Models.ErrorResponse;
using Lando.Alexa.SmartHome.Tests.Support;
using Lando.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lando.Alexa.SmartHome.Handlers.Directives.Tests;

/// <summary>
/// <see cref="AcceptGrantDirectiveHandler"/> runs once per skill-enable. The
/// three-step flow (introspect grantee, exchange code, persist refresh token)
/// each have failure branches that must surface as
/// <see cref="ErrorType.AcceptGrantFailed"/>.
/// </summary>
public class AcceptGrantDirectiveHandlerTests
{
    private static readonly IOptions<JsonSerializerOptions> JsonOptions = Options.Create(new JsonSerializerOptions());

    /// <summary>
    /// Happy path: introspect resolves user_id, exchanged token includes
    /// refresh_token, store records (user_id, refresh).
    /// </summary>
    [Fact]
    public async Task Persists_refresh_token_and_returns_AcceptGrantResponse()
    {
        var (sut, store, client) = BuildSut();
        client.Setup(c => c.GetAsync("grantee-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TokenInfo { UserId = "amzn1.account.ABC" });
        client.Setup(c => c.ExchangeCodeAsync("code-from-alexa", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Token { AccessToken = "at", RefreshToken = "rt", ExpiresIn = 3600 });

        var response = await sut.HandleAsync(BuildRequest(), CancellationToken.None);

        response.Event.Header.Namespace.ShouldBe(Namespaces.Authorization);
        response.Event.Header.Name.ShouldBe(EventNames.AcceptGrantResponse);
        store.Verify(s => s.SaveAsync("amzn1.account.ABC", "rt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Throws_AcceptGrantFailed_when_introspect_returns_null()
    {
        var (sut, _, client) = BuildSut();
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TokenInfo?)null);

        var ex = await Should.ThrowAsync<AlexaSmartHomeException>(
            () => sut.HandleAsync(BuildRequest(), CancellationToken.None));
        ex.Error.ShouldBe(ErrorType.AcceptGrantFailed);
    }

    [Fact]
    public async Task Throws_AcceptGrantFailed_when_introspect_returns_empty_user_id()
    {
        var (sut, _, client) = BuildSut();
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TokenInfo { UserId = "" });

        var ex = await Should.ThrowAsync<AlexaSmartHomeException>(
            () => sut.HandleAsync(BuildRequest(), CancellationToken.None));
        ex.Error.ShouldBe(ErrorType.AcceptGrantFailed);
    }

    [Fact]
    public async Task Throws_AcceptGrantFailed_when_exchange_returns_no_refresh_token()
    {
        var (sut, _, client) = BuildSut();
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TokenInfo { UserId = "amzn1.account.ABC" });
        client.Setup(c => c.ExchangeCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Token { AccessToken = "at", RefreshToken = null, ExpiresIn = 3600 });

        var ex = await Should.ThrowAsync<AlexaSmartHomeException>(
            () => sut.HandleAsync(BuildRequest(), CancellationToken.None));
        ex.Error.ShouldBe(ErrorType.AcceptGrantFailed);
    }

    [Fact]
    public async Task Wraps_LwaTokenException_as_AcceptGrantFailed()
    {
        var inner = new LwaTokenException("upstream said 401");
        var (sut, _, client) = BuildSut();
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TokenInfo { UserId = "amzn1.account.ABC" });
        client.Setup(c => c.ExchangeCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(inner);

        var ex = await Should.ThrowAsync<AlexaSmartHomeException>(
            () => sut.HandleAsync(BuildRequest(), CancellationToken.None));
        ex.Error.ShouldBe(ErrorType.AcceptGrantFailed);
        ex.InnerException.ShouldBeSameAs(inner);
    }

    [Fact]
    public async Task Wraps_unexpected_exception_as_AcceptGrantFailed()
    {
        var inner = new InvalidOperationException("disk full");
        var (sut, _, client) = BuildSut();
        client.Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TokenInfo { UserId = "amzn1.account.ABC" });
        client.Setup(c => c.ExchangeCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(inner);

        var ex = await Should.ThrowAsync<AlexaSmartHomeException>(
            () => sut.HandleAsync(BuildRequest(), CancellationToken.None));
        ex.Error.ShouldBe(ErrorType.AcceptGrantFailed);
        ex.InnerException.ShouldBeSameAs(inner);
    }

    /// <summary>
    /// #218 regression: the "Handling directive … with payload" line serialises the
    /// typed payload under redaction. It printed <c>grant.code</c> in clear (seen live
    /// 2026-12-14 02:39:55 UTC) because <see cref="Grant.Code"/> was a plain string.
    /// Both secrets must be masked in the log, and the real code must still reach LWA.
    /// </summary>
    [Fact]
    public async Task Directive_log_line_masks_grant_code_and_grantee_token()
    {
        var logger = new RecordingLogger();
        var (sut, _, client) = BuildSut(logger);
        client.Setup(c => c.GetAsync("grantee-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TokenInfo { UserId = "amzn1.account.ABC" });
        client.Setup(c => c.ExchangeCodeAsync("code-from-alexa", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Token { AccessToken = "at", RefreshToken = "rt", ExpiresIn = 3600 });

        await sut.HandleAsync(BuildRequest(), CancellationToken.None);

        var line = logger.Messages.Where(m => m.Contains("with payload:")).ShouldHaveSingleItem();
        line.ShouldContain("\"code\":\"**********\"");
        line.ShouldContain("\"token\":\"**********\"");
        logger.Messages.ShouldAllBe(m => !m.Contains("code-from-alexa") && !m.Contains("grantee-token"));
        client.Verify(c => c.ExchangeCodeAsync("code-from-alexa", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// The code still deserialises from Alexa's wire shape into <see cref="Grant.Code"/>.
    /// </summary>
    [Fact]
    public void Grant_code_deserialises_from_wire_json()
    {
        var payload = JsonSerializer.Deserialize<AcceptGrantPayload>(
            """{"grant":{"type":"OAuth2.AuthorizationCode","code":"ANUbUKCJqlBOpMhwYWxU"},"grantee":{"type":"BearerToken","token":"access-token-from-skill"}}""");

        payload.ShouldNotBeNull();
        payload.Grant.Code.Value.ShouldBe("ANUbUKCJqlBOpMhwYWxU");
        payload.Grantee.Token.Value.ShouldBe("access-token-from-skill");
    }

    /// <summary>
    /// Composes the SUT around mocked <see cref="ITokenStore"/> + nested
    /// <see cref="ITokenClient"/>.
    /// </summary>
    private static (AcceptGrantDirectiveHandler Sut, Mock<ITokenStore> Store, Mock<ITokenClient> Client) BuildSut(
        ILogger<AcceptGrantDirectiveHandler>? logger = null)
    {
        var client = new Mock<ITokenClient>();
        var store = new Mock<ITokenStore>();
        store.SetupGet(s => s.Client).Returns(client.Object);
        store.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var sut = new AcceptGrantDirectiveHandler(validator: null!, JsonOptions, store.Object,
            logger ?? NullLogger<AcceptGrantDirectiveHandler>.Instance);
        return (sut, store, client);
    }

    private static Request BuildRequest()
        => RequestFixtures.Directive(
            Namespaces.Authorization, DirectiveNames.AcceptGrant,
            payload: new AcceptGrantPayload
            {
                Grant = new Grant { Type = GrantType.OAuth2AuthorizationCode, Code = new SecureString("code-from-alexa") },
                Grantee = new Grantee { Type = "BearerToken", Token = new SecureString("grantee-token") },
            });

    private sealed class RecordingLogger : ILogger<AcceptGrantDirectiveHandler>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
