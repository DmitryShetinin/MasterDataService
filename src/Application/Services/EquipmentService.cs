using AutoMapper;
using Domain.Entities;
using Infrastructure.Outbox;
using System.Text.Json;

public class EquipmentService : IEquipmentService
{
    private readonly IRepository<Equipment> _equipmentRepo;
    private readonly IRepository<Plant> _plantRepo;
    private readonly IMapper _mapper;
    private readonly IOutboxWriter _outboxWriter;

    public EquipmentService(
        IRepository<Equipment> equipmentRepo,
        IRepository<Plant> plantRepo,
        IMapper mapper,
        IOutboxWriter outboxWriter)
    {
        _equipmentRepo = equipmentRepo;
        _plantRepo = plantRepo;
        _mapper = mapper;
        _outboxWriter = outboxWriter;
    }

    public async Task<IEnumerable<EquipmentResponseDto>> GetAllAsync()
    {
        var equipments = await _equipmentRepo.GetAllAsync();
        return _mapper.Map<IEnumerable<EquipmentResponseDto>>(equipments);
    }

    public async Task<EquipmentResponseDto?> GetByIdAsync(Guid id)
    {
        var equipment = await _equipmentRepo.GetByIdAsync(id);
        return equipment == null ? null : _mapper.Map<EquipmentResponseDto>(equipment);
    }

    public async Task<EquipmentResponseDto> CreateAsync(EquipmentCreateDto dto)
    {
        var plantExists = await _plantRepo.GetByIdAsync(dto.PlantId) != null;
        if (!plantExists)
            throw new ArgumentException($"Plant with id {dto.PlantId} not found.");

        var equipment = _mapper.Map<Equipment>(dto);
        equipment.Id = Guid.NewGuid();

        await _equipmentRepo.AddAsync(equipment);

        var payload = JsonSerializer.Serialize(new
        {
            EventType = nameof(CreateEquipmentEvent),
            EquipmentId = equipment.Id,
            equipment.PlantId,
            equipment.Name,
            Timestamp = DateTime.UtcNow
        });
        await _outboxWriter.AddAsync(nameof(CreateEquipmentEvent), payload, equipment.PlantId.ToString());

        // Одна транзакция: equipment + outbox
        await _equipmentRepo.SaveChangesAsync();

        return _mapper.Map<EquipmentResponseDto>(equipment);
    }

    public async Task<EquipmentResponseDto?> UpdateAsync(Guid id, EquipmentUpdateDto dto)
    {
        var equipment = await _equipmentRepo.GetByIdAsync(id);
        if (equipment == null)
            return null;

        _mapper.Map(dto, equipment);
        _equipmentRepo.Update(equipment);

        var payload = JsonSerializer.Serialize(new
        {
            EventType = nameof(UpdateEquipmentEvent),
            EquipmentId = equipment.Id,
            equipment.PlantId,
            equipment.Name,
            Timestamp = DateTime.UtcNow
        });
        await _outboxWriter.AddAsync(nameof(UpdateEquipmentEvent), payload, equipment.PlantId.ToString());

        await _equipmentRepo.SaveChangesAsync();

        return _mapper.Map<EquipmentResponseDto>(equipment);
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var equipment = await _equipmentRepo.GetByIdAsync(id);
        if (equipment == null)
            return false;

        _equipmentRepo.Delete(equipment);

        var payload = JsonSerializer.Serialize(new
        {
            EventType = nameof(DeleteEquipmentEvent),
            EquipmentId = equipment.Id,
            equipment.PlantId,
            equipment.Name,
            Timestamp = DateTime.UtcNow
        });
        await _outboxWriter.AddAsync(nameof(DeleteEquipmentEvent), payload, equipment.PlantId.ToString());

        await _equipmentRepo.SaveChangesAsync();

        return true;
    }
}