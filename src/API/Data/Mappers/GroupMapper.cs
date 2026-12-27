using API.Data.Mappers.GroupMapperDTOs;
using Riok.Mapperly.Abstractions;

namespace API.Data.Mappers;

[Mapper(AutoUserMappings = false)]
public partial class GroupMapper
{
#pragma warning disable RMG020
    public partial GroupDTO GroupToGroupDTO(Group group);
#pragma warning restore RMG020

    private Guid MapGroupParentChildLinkToGuidForParents(GroupParentChildLink link) => link.ParentId;
    private Guid MapGroupParentChildLinkToGuidForChildren(GroupParentChildLink link) => link.ChildId;

    public IEnumerable<RoleDTO> GroupToRoleDTO(Group group)
    {
        return group.Roles.Select(this.RoleToDTO);
    }

    public RoleDTO RoleToDTO<T>(IRole<T> role) where T : IPermission
    {
        return new RoleDTO(role.Id, role.Name, role.Permissions.Select(x => x.Identifier)
            .ToList(), role.RoleMembers.Select(x => x.Id)
            .ToList()
            .Concat(role.RoleGroupMembers.SelectMany(x => x.Members)
                .Select(x => x.Id))
            .Distinct()
            .ToList());
    }
}
