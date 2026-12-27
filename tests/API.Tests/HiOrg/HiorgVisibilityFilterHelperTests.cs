using API.Data;
using Xunit;

namespace API.Tests.HiOrg;

public class HiorgVisibilityFilterHelperTests
{
    [Fact]
    public void FilterByHiorgVisibility_LoggedInUserWithoutGroups_ReturnsEmpty()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = null
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>();
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Empty(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_NoSharedGroups_ReturnsEmpty()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string>()
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupB" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>();
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Empty(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_SharedGroupWithBothFlagsFalse_ReturnsUser()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string>()
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = false,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Single(result);
        Assert.Contains(targetUser, result);
    }

    [Fact]
    public void FilterByHiorgVisibility_CannotSeeOtherGroupsTrueWithoutAdvancedPermissions_ReturnsEmpty()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string>() // No advanced rights
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Empty(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_CannotSeeOtherGroupsTrueWithAdvancedPermissions_ReturnsUser()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string> { "mitarbeiter" } // Advanced rights
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Single(result);
        Assert.Contains(targetUser, result);
    }

    [Fact]
    public void FilterByHiorgVisibility_CannotSeeOtherGroupsEvenWithAdvancedPermissionsTrue_ReturnsEmpty()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string> { "mitarbeiter", "admin" } // Advanced rights
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = true // Hidden for everyone
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Empty(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_MultipleSharedGroupsOneUnrestricted_ReturnsUser()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA", "GroupB", "GroupC" },
            HiOrgPermissions = new List<string>()
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupB", "GroupC" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupB",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = true
            },
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupC",
                CannotSeeOtherGroups = false, // This group allows it
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Single(result);
        Assert.Contains(targetUser, result);
    }

    [Fact]
    public void FilterByHiorgVisibility_MultipleSharedGroupsAllRestricted_ReturnsEmpty()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA", "GroupB" },
            HiOrgPermissions = new List<string>()
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA", "GroupB" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = true
            },
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupB",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = true
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Empty(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_AdvancedPermissionLeitungsteam_ReturnsUser()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string> { "admin" } // Also an advanced right
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Single(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_MixedPermissions_IdentifiesAdvanced()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string> { "termine", "mitarbeiter", "kurse" } // "mitarbeiter" is an advanced right
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>
        {
            new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = "GroupA",
                CannotSeeOtherGroups = true,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            }
        };
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Single(result);
    }

    [Fact]
    public void FilterByHiorgVisibility_GroupNotInSettings_AssumesBothFlagsFalse_ReturnsUser()
    {
        var loggedInUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user1",
            Name = "User 1",
            HiorgGroupNames = new List<string> { "GroupA" },
            HiOrgPermissions = new List<string>()
        };

        var targetUser = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "user2",
            Name = "User 2",
            HiorgGroupNames = new List<string> { "GroupA" }
        };

        var visibilitySettings = new List<HiorgGroupVisibility>(); // GroupA has no settings
        var usersToFilter = new List<UserEntity> { targetUser };

        var result = HiorgVisibilityFilterHelper.FilterByHiorgVisibility(loggedInUser, visibilitySettings, usersToFilter);

        Assert.Single(result); // Groups without settings are visible
    }
}
