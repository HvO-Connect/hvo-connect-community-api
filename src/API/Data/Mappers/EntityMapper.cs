using API.Data.Mappers.GroupMapperDTOs;
using Riok.Mapperly.Abstractions;

namespace API.Data.Mappers;

[Mapper(AutoUserMappings = false)]
public partial class EntityMapper
{
    public EntityDTO EntityToDTO(IEntity entity)
    {
        IEnumerable<LeanGroupDTO>? memberOfGroups = null;
        if (entity.GroupRoles is not null)
        {
            memberOfGroups = entity.GroupRoles.Select(x => x.Group).Select(g => new LeanGroupDTO(g.Id, g.Name));
        }

        return new EntityDTO(entity.Id, entity.Name, memberOfGroups);
    }

    public UserEntityDTO UserEntityToDTO(UserEntity entity)
    {
        IEnumerable<LeanGroupDTO>? memberOfGroups = null;
        if (entity.GroupRoles is not null)
        {
            memberOfGroups = entity.GroupRoles.Select(x => x.Group).Select(g => new LeanGroupDTO(g.Id, g.Name));
        }

        IEnumerable<LeanGroupEntityDTO>? memberOfGroupEntities = null;
        if (entity.MemberOfGroupEntities is not null)
        {
            memberOfGroupEntities = entity.MemberOfGroupEntities.Select(ge => new LeanGroupEntityDTO(ge.Id, ge.Name));
        }
        IEnumerable<LeanGroupEntityDTO>? memberOfAppRoles = null;
        if (entity.MemberOfGroupEntities is not null)
        {
            memberOfAppRoles = entity.AppRoles.Select(ge => new LeanGroupEntityDTO(ge.Id, ge.Name));
        }
        IEnumerable<LeanGroupEntityDTO>? memberOfGroupRoles = null;
        if (entity.MemberOfGroupEntities is not null)
        {
            memberOfGroupRoles = entity.GroupRoles.Select(ge => new LeanGroupEntityDTO(ge.Id, ge.Name));
        }


        return new UserEntityDTO(entity.Id, entity.Name, memberOfGroups, memberOfGroupEntities,memberOfGroupRoles,memberOfAppRoles, entity.FirstName,
            entity.LastName);
    }

    public GroupEntityDTO GroupEntityToDTO(GroupEntity entity)
    {
        IEnumerable<LeanGroupDTO>? memberOfGroups = null;
        if (entity.GroupRoles is not null)
        {
            memberOfGroups = entity.GroupRoles.Select(x => x.Group).Select(g => new LeanGroupDTO(g.Id, g.Name));
        }

        IEnumerable<LeanUserEntity>? members = null;
        if (entity.Members is not null)
        {
            members = entity.Members.Select(ge => new LeanUserEntity(ge.Id, ge.Name));
        }

        return new GroupEntityDTO(entity.Id, entity.Name, memberOfGroups, members);
    }
}
