using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using HVO.Domain;
using API.Data;

namespace API.Tests.StatisticTests;

// Every endpoint with and without the rights
public class HierarchieStatisticTests : StatisticControllerTestBase
{
    [Fact]
    public async Task GetGroupStatistic_WithPermission_ReturnsOk()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        var templateId = Guid.NewGuid().ToString();
        var date = DateTime.UtcNow.Date;
        var protocol = CreateMockProtocolOwner(templateId, groupId.ToString(), date);
        SetupMockSearchResponse(new List<ProtocolOwner> { protocol });

        var start = date.ToString("o");
        var end = date.ToString("o");

        var result = await Controller.GetGroupStatistic(templateId, start, end);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(templateId, json.GetProperty("TemplateId").GetString());
        Assert.Equal(1, json.GetProperty("Count").GetInt32());
    }

    [Fact]
    public async Task GetGroupStatistic_WithoutPermission_ReturnsForbid()
    {
        await SetupAuthenticatedUserWithoutPermissions();

        var templateId = Guid.NewGuid().ToString();
        var start = DateTime.UtcNow.AddDays(-1).ToString("o");
        var end = DateTime.UtcNow.ToString("o");

        var result = await Controller.GetGroupStatistic(templateId, start, end);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task GetFieldStatistic_WithPermission_ReturnsOk()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f1";
        var date = DateTime.UtcNow.Date;
        var protocol = CreateMockProtocolOwner(templateId, groupId.ToString(), date, fieldId, new List<string?> { "v1" });
        SetupMockSearchResponse(new List<ProtocolOwner> { protocol });

        var start = date.ToString("o");
        var end = date.ToString("o");

        var result = await Controller.GetFieldStatistic(templateId, fieldId, start, end);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(1, json.GetProperty("TotalProtocols").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_WithoutPermission_ReturnsForbid()
    {
        await SetupAuthenticatedUserWithoutPermissions();

        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f1";
        var start = DateTime.UtcNow.AddDays(-1).ToString("o");
        var end = DateTime.UtcNow.ToString("o");

        var result = await Controller.GetFieldStatistic(templateId, fieldId, start, end);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_WithPermission_ReturnsOk()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f1";
        const string value = "v1";
        var protocol = CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.Date, fieldId, new List<string?> { value });
        SetupMockSearchResponse(new List<ProtocolOwner> { protocol });
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, value);

        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(value, json.GetProperty("SearchValue").GetString());
        Assert.Equal(1, json.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_WithoutPermission_ReturnsForbid()
    {
        await SetupAuthenticatedUserWithoutPermissions();

        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f1";
        const string value = "v1";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, value);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task Hierarchy_GetGroupStatistic_ParentPermissionWithoutReadChildGroupStatistics_DoesNotIncludeChild()
    {
        // Without read_child_group_statistics, protocols of subgroups are not returned.
        var (userId, parentGroupId) = await SetupAuthenticatedUserWithPermissions(includeReadStatistics: true, includeReadChildGroupStatistics: false);

        var childGroupId = Guid.NewGuid();
        var childGroup = new Group { Id = childGroupId, Name = "Child", Roles = new List<GroupRole>(), UserMembers = new List<UserEntity>(), GroupEntityMembers = new List<GroupEntity>(), UserOwnerId = userId };
        await DbContext.Groups.AddAsync(childGroup);
        await DbContext.GroupParentChildLinks.AddAsync(new GroupParentChildLink { ParentId = parentGroupId, ChildId = childGroupId });
        await DbContext.SaveChangesAsync();

        var templateId = Guid.NewGuid().ToString();
        var protocol = CreateMockProtocolOwner(templateId, childGroupId.ToString(), DateTime.UtcNow.Date);

        SetupMockSearchResponse(new List<ProtocolOwner>());

        var result = await Controller.GetGroupStatistic(templateId, DateTime.UtcNow.AddDays(-1).ToString("o"), DateTime.UtcNow.ToString("o"));
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(0, json.GetProperty("Count").GetInt32());
    }

    [Fact]
    public async Task Hierarchy_GetGroupStatistic_WithReadChildGroupStatistics_IncludesChild()
    {
        var (userId, parentGroupId) = await SetupAuthenticatedUserWithPermissions(includeReadStatistics: true, includeReadChildGroupStatistics: true);

        var childGroupId = Guid.NewGuid();
        var childGroup = new Group { Id = childGroupId, Name = "Child", Roles = new List<GroupRole>(), UserMembers = new List<UserEntity>(), GroupEntityMembers = new List<GroupEntity>(), UserOwnerId = userId };
        await DbContext.Groups.AddAsync(childGroup);
        await DbContext.GroupParentChildLinks.AddAsync(new GroupParentChildLink { ParentId = parentGroupId, ChildId = childGroupId });
        await DbContext.SaveChangesAsync();

        var templateId = Guid.NewGuid().ToString();
        var protocol = CreateMockProtocolOwner(templateId, childGroupId.ToString(), DateTime.UtcNow.Date);
        SetupMockSearchResponse(new List<ProtocolOwner> { protocol });

        var result = await Controller.GetGroupStatistic(templateId, DateTime.UtcNow.AddDays(-1).ToString("o"), DateTime.UtcNow.ToString("o"));
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(1, json.GetProperty("Count").GetInt32());
    }

    [Fact]
    public async Task Hierarchy_GetFieldStatistic_ParentPermissionWithoutReadChildGroupStatistics_DoesNotIncludeChild()
    {
        var (userId, parentGroupId) = await SetupAuthenticatedUserWithPermissions(includeReadStatistics: true, includeReadChildGroupStatistics: false);

        var childGroupId = Guid.NewGuid();
        var childGroup = new Group { Id = childGroupId, Name = "Child", Roles = new List<GroupRole>(), UserMembers = new List<UserEntity>(), GroupEntityMembers = new List<GroupEntity>(), UserOwnerId = userId };
        await DbContext.Groups.AddAsync(childGroup);
        await DbContext.GroupParentChildLinks.AddAsync(new GroupParentChildLink { ParentId = parentGroupId, ChildId = childGroupId });
        await DbContext.SaveChangesAsync();

        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f-hier";
        var protocol = CreateMockProtocolOwner(templateId, childGroupId.ToString(), DateTime.UtcNow.Date, fieldId, new List<string?> { "v" });

        SetupMockSearchResponse(new List<ProtocolOwner>());

        var result = await Controller.GetFieldStatistic(templateId, fieldId, DateTime.UtcNow.AddDays(-1).ToString("o"), DateTime.UtcNow.ToString("o"));
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(0, json.GetProperty("TotalProtocols").GetInt32());
    }

    [Fact]
    public async Task Hierarchy_GetFieldStatistic_WithReadChildGroupStatistics_IncludesChild()
    {
        var (userId, parentGroupId) = await SetupAuthenticatedUserWithPermissions(includeReadStatistics: true, includeReadChildGroupStatistics: true);

        var childGroupId = Guid.NewGuid();
        var childGroup = new Group { Id = childGroupId, Name = "Child", Roles = new List<GroupRole>(), UserMembers = new List<UserEntity>(), GroupEntityMembers = new List<GroupEntity>(), UserOwnerId = userId };
        await DbContext.Groups.AddAsync(childGroup);
        await DbContext.GroupParentChildLinks.AddAsync(new GroupParentChildLink { ParentId = parentGroupId, ChildId = childGroupId });
        await DbContext.SaveChangesAsync();

        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f-hier";
        var protocol = CreateMockProtocolOwner(templateId, childGroupId.ToString(), DateTime.UtcNow.Date, fieldId, new List<string?> { "v" });
        SetupMockSearchResponse(new List<ProtocolOwner> { protocol });

        var result = await Controller.GetFieldStatistic(templateId, fieldId, DateTime.UtcNow.AddDays(-1).ToString("o"), DateTime.UtcNow.ToString("o"));
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(1, json.GetProperty("TotalProtocols").GetInt32());
    }

    [Fact]
    public async Task Hierarchy_GetProtocolsByFieldValue_ParentPermissionWithoutReadChildGroupStatistics_DoesNotIncludeChild()
    {
        var (userId, parentGroupId) = await SetupAuthenticatedUserWithPermissions(includeReadStatistics: true, includeReadChildGroupStatistics: false);

        var childGroupId = Guid.NewGuid();
        var childGroup = new Group { Id = childGroupId, Name = "Child", Roles = new List<GroupRole>(), UserMembers = new List<UserEntity>(), GroupEntityMembers = new List<GroupEntity>(), UserOwnerId = userId };
        await DbContext.Groups.AddAsync(childGroup);
        await DbContext.GroupParentChildLinks.AddAsync(new GroupParentChildLink { ParentId = parentGroupId, ChildId = childGroupId });
        await DbContext.SaveChangesAsync();

        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f-hier";
        const string value = "v";
        var protocol = CreateMockProtocolOwner(templateId, childGroupId.ToString(), DateTime.UtcNow.Date, fieldId, new List<string?> { value });

        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse(0);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, value);
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(0, json.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task Hierarchy_GetProtocolsByFieldValue_WithReadChildGroupStatistics_IncludesChild()
    {
        var (userId, parentGroupId) = await SetupAuthenticatedUserWithPermissions(includeReadStatistics: true, includeReadChildGroupStatistics: true);

        var childGroupId = Guid.NewGuid();
        var childGroup = new Group { Id = childGroupId, Name = "Child", Roles = new List<GroupRole>(), UserMembers = new List<UserEntity>(), GroupEntityMembers = new List<GroupEntity>(), UserOwnerId = userId };
        await DbContext.Groups.AddAsync(childGroup);
        await DbContext.GroupParentChildLinks.AddAsync(new GroupParentChildLink { ParentId = parentGroupId, ChildId = childGroupId });
        await DbContext.SaveChangesAsync();

        var templateId = Guid.NewGuid().ToString();
        const string fieldId = "f-hier";
        const string value = "v";
        var protocol = CreateMockProtocolOwner(templateId, childGroupId.ToString(), DateTime.UtcNow.Date, fieldId, new List<string?> { value });
        SetupMockSearchResponse(new List<ProtocolOwner> { protocol });
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, value);
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = ToJsonElement(ok.Value!);
        Assert.Equal(1, json.GetProperty("TotalMatchingProtocols").GetInt32());
    }
}
