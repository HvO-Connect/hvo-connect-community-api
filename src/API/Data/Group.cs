using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace API.Data;

public class Group
{
    public Guid Id { get; set; }
    public string Name { get; set; }
    public ICollection<GroupRole> Roles { get; set; }
    public bool IsArchived { get; set; }
    public ICollection<GroupParentChildLink> Parents { get; set; } = new HashSet<GroupParentChildLink>();
    public ICollection<GroupParentChildLink> Children { get; set; } = new HashSet<GroupParentChildLink>();

    [NotMapped]
    public IEntity Owner {
        get => UserEntityOwner is not null ? UserEntityOwner : GroupEntityOwner;
        set
        {
            switch (value)
            {
                case UserEntity userEntity:
                {
                    UserEntityOwner = userEntity;
                    UserOwnerId = userEntity.Id;

                    GroupEntityOwner = null;
                    GroupOwnerId = null;
                    break;
                }
                case GroupEntity groupEntity:
                {
                    GroupEntityOwner = groupEntity;
                    GroupOwnerId = groupEntity.Id;

                    UserEntityOwner = null;
                    UserOwnerId =null ;
                    break;
                }
            }
        }
    }
    [NotMapped]
    public Guid? OwnerId {
        get => UserOwnerId ?? GroupOwnerId;
        set {
            switch (this.Owner)
            {
                case UserEntity userEntity:
                {
                    UserOwnerId =value;
                    GroupOwnerId = null;
                    break;
                }
                case GroupEntity groupEntity:
                {
                    GroupOwnerId = value;
                    UserOwnerId = null;
                    break;
                }
            }
        }
    }

    [ForeignKey(nameof(GroupOwnerId))]
    public virtual GroupEntity? GroupEntityOwner { get; set; }

    [ForeignKey(nameof(UserOwnerId))]
    public virtual UserEntity? UserEntityOwner { get; set; }

    public Guid? GroupOwnerId { get; set; }
    public Guid? UserOwnerId { get; set; }
    public ICollection<UserEntity> UserMembers { get; set; }
    public ICollection<GroupEntity> GroupEntityMembers { get; set; }

}
