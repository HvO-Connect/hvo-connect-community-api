using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace API.Authorization;

public class PermissionRequirementPolicyProvider : IAuthorizationPolicyProvider
{
    private const string PolicyPrefix = "Permission";
    private readonly DefaultAuthorizationPolicyProvider _fallbackPolicyProvider;

    public PermissionRequirementPolicyProvider(IOptions<AuthorizationOptions> options)
    {
        _fallbackPolicyProvider = new DefaultAuthorizationPolicyProvider(options);
    }

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(PolicyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return _fallbackPolicyProvider.GetPolicyAsync(policyName);
        }

        var parts = policyName.Split('@');
        var permission = parts[1];
        string? groupRouteParameter = null;
        if (parts.Length > 2)
        {
            groupRouteParameter = parts[2];
        }
        var policy = new AuthorizationPolicyBuilder();
        policy.AddRequirements(new PermissionRequirement(permission, groupRouteParameter));
        return Task.FromResult<AuthorizationPolicy?>(policy.Build());
    }

    public async Task<AuthorizationPolicy> GetDefaultPolicyAsync()
    {
        return await _fallbackPolicyProvider.GetDefaultPolicyAsync();
    }

    public async Task<AuthorizationPolicy?> GetFallbackPolicyAsync()
    {
        return await _fallbackPolicyProvider.GetFallbackPolicyAsync();
    }
}