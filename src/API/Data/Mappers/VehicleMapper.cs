using API.Data.Mappers.VehicleMapperDTOs;
using Riok.Mapperly.Abstractions;

namespace API.Data.Mappers;

[Mapper(AutoUserMappings = false)]
public partial class VehicleMapper
{
#pragma warning disable RMG020
    public partial VehicleDTO VehicleToVehicleDTO(Vehicle vehicle);
#pragma warning restore RMG020
}
