using MediatR;

public record CreateEquipmentEvent(Guid EquipmentId, Guid PlantId, string Name) : INotification;
public record UpdateEquipmentEvent(Guid EquipmentId, Guid PlantId, string Name) : INotification;
public record DeleteEquipmentEvent(Guid EquipmentId, Guid PlantId, string Name) : INotification;