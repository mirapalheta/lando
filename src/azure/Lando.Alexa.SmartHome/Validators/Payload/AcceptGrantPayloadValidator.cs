using FluentValidation;
using Lando.Alexa.SmartHome.Models.Authorization;

namespace Lando.Alexa.SmartHome.Validators.Payload;

/// <summary>
/// Validates the inbound <see cref="AcceptGrantPayload"/>. Only structural checks live
/// here — the actual code exchange happens in <c>AcceptGrantDirectiveHandler</c>, since
/// a failed exchange must surface as an <c>ACCEPT_GRANT_FAILED</c> error, not a generic
/// validation error. The secret fields are <see cref="SecureString"/> structs, so their
/// rules check <c>.Value</c>: <c>NotEmpty</c> on the struct itself only rejects
/// <c>default</c> and would let <c>""</c> through.
/// </summary>
public class AcceptGrantPayloadValidator : AbstractValidator<AcceptGrantPayload>
{
    public AcceptGrantPayloadValidator()
    {
        RuleFor(p => p.Grant).NotNull().WithMessage("AcceptGrant.payload.grant is required");
        When(p => p.Grant is not null, () =>
        {
            RuleFor(p => p.Grant.Type).NotEmpty().WithMessage("AcceptGrant.payload.grant.type is required");
            RuleFor(p => p.Grant.Code.Value).NotEmpty().WithMessage("AcceptGrant.payload.grant.code is required");
        });

        RuleFor(p => p.Grantee).NotNull().WithMessage("AcceptGrant.payload.grantee is required");
        When(p => p.Grantee is not null, () =>
        {
            RuleFor(p => p.Grantee.Type).NotEmpty().WithMessage("AcceptGrant.payload.grantee.type is required");
            RuleFor(p => p.Grantee.Token.Value).NotEmpty().WithMessage("AcceptGrant.payload.grantee.token is required");
        });
    }
}
