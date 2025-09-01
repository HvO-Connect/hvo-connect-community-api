using System.ComponentModel.DataAnnotations.Schema;

namespace API.Data;

public interface IRole<T> where T: IPermission
{
    public Guid Id { get; set; }
    public string Name { get; set; }
    public ICollection<T> Permissions { get; set; }
    [NotMapped]
    public ICollection<IEntity> RoleMembers => this.RoleUserMembers.Concat(RoleGroupMembers.Cast<IEntity>()).ToList();

    public ICollection<UserEntity> RoleUserMembers { get; set; }
    public ICollection<GroupEntity> RoleGroupMembers { get; set; }

}
