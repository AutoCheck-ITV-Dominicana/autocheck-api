// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using AutoCheck.Api.Features.Auth;
using AutoCheck.Api.Features.Auth.Common;

namespace AutoCheck.Api.Features.Auth.Common;

public static class AuthSupport
{
    public static void Password<T>(FluentValidation.IRuleBuilderInitial<T, string> rule) => rule.NotEmpty().MinimumLength(8).MaximumLength(256).Matches(@"\p{Lu}").Matches(@"\p{Ll}").Matches(@"[0-9]").Matches(@"[\p{P}\p{S}]");
}
