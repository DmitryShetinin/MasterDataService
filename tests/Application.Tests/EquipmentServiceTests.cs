using AutoMapper;
using Domain.Entities;
using FluentAssertions;
using Infrastructure.Outbox;
using Moq;

namespace Application.Tests;

public class EquipmentServiceTests
{
    private readonly Mock<IRepository<Equipment>> _equipmentRepo = new();
    private readonly Mock<IRepository<Plant>> _plantRepo = new();
    private readonly Mock<IMapper> _mapper = new();
    private readonly Mock<IOutboxWriter> _outbox = new();
    private readonly EquipmentService _sut;

    public EquipmentServiceTests()
    {
        _sut = new EquipmentService(_equipmentRepo.Object, _plantRepo.Object, _mapper.Object, _outbox.Object);
    }

    [Fact]
    public async Task CreateAsync_WithValidPlant_SavesEquipmentAndOutbox()
    {
        var plantId = Guid.NewGuid();
        var equipment = new Equipment { Id = Guid.NewGuid(), PlantId = plantId, Name = "Pump A1" };
        var dto = new EquipmentCreateDto { PlantId = plantId, Name = "Pump A1" };

        _plantRepo.Setup(r => r.GetByIdAsync(plantId, It.IsAny<CancellationToken>())).ReturnsAsync(new Plant { Id = plantId });
        _mapper.Setup(m => m.Map<Equipment>(dto)).Returns(equipment);

        _mapper.Setup(m => m.Map<EquipmentResponseDto>(It.IsAny<Equipment>()))
        .Returns<Equipment>(e => new EquipmentResponseDto { Id = e.Id, PlantId = e.PlantId, Name = e.Name });


        var result = await _sut.CreateAsync(dto);

        result.Id.Should().Be(equipment.Id);
        _equipmentRepo.Verify(r => r.AddAsync(equipment, It.IsAny<CancellationToken>()), Times.Once);
        _equipmentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _outbox.Verify(o => o.AddAsync("CreateEquipmentEvent", It.Is<string>(p => p.Contains(equipment.Id.ToString()) && p.Contains("Pump A1")), plantId.ToString(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_WithMissingPlant_ThrowsArgumentException()
    {
        var dto = new EquipmentCreateDto { PlantId = Guid.NewGuid(), Name = "Ghost" };
        _plantRepo.Setup(r => r.GetByIdAsync(dto.PlantId, It.IsAny<CancellationToken>())).ReturnsAsync((Plant?)null);

        var act = async () => await _sut.CreateAsync(dto);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage($"Plant with id {dto.PlantId} not found.*");
        _equipmentRepo.Verify(r => r.AddAsync(It.IsAny<Equipment>(), It.IsAny<CancellationToken>()), Times.Never);
        _outbox.Verify(o => o.AddAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_WithExistingEquipment_PublishesOutbox()
    {
        var id = Guid.NewGuid();
        var equipment = new Equipment { Id = id, PlantId = Guid.NewGuid(), Name = "Old" };
        var dto = new EquipmentUpdateDto { Name = "New" };

        _equipmentRepo.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(equipment);
        _mapper.Setup(m => m.Map(dto, equipment));
        _mapper.Setup(m => m.Map<EquipmentResponseDto>(equipment)).Returns(new EquipmentResponseDto { Id = id, Name = "New" });

        var result = await _sut.UpdateAsync(id, dto);

        result.Should().NotBeNull();
        _outbox.Verify(o => o.AddAsync("UpdateEquipmentEvent", It.Is<string>(p => p.Contains(id.ToString())), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_WithMissingEquipment_ReturnsNull()
    {
        _equipmentRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Equipment?)null);

        var result = await _sut.UpdateAsync(Guid.NewGuid(), new EquipmentUpdateDto { Name = "X" });

        result.Should().BeNull();
        _outbox.Verify(o => o.AddAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAsync_WithExistingEquipment_RemovesAndPublishesOutbox()
    {
        var id = Guid.NewGuid();
        var equipment = new Equipment { Id = id, PlantId = Guid.NewGuid(), Name = "Pump" };

        _equipmentRepo.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(equipment);

        var result = await _sut.DeleteAsync(id);

        result.Should().BeTrue();
        _equipmentRepo.Verify(r => r.Delete(equipment), Times.Once);
        _outbox.Verify(o => o.AddAsync("DeleteEquipmentEvent", It.Is<string>(p => p.Contains(id.ToString())), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
