using API.Commands;
using API.Services.Export;
using MediatR;

namespace API.Commands.Handlers;

public sealed class DeleteSystemExportCommandHandler
    : IRequestHandler<DeleteSystemExportCommand, bool>
{
    private readonly IExportStorageService _storageService;
    private readonly ILogger<DeleteSystemExportCommandHandler> _logger;

    public DeleteSystemExportCommandHandler(
        IExportStorageService storageService,
        ILogger<DeleteSystemExportCommandHandler> logger)
    {
        _storageService = storageService;
        _logger = logger;
    }

    public async Task<bool> Handle(DeleteSystemExportCommand request, CancellationToken ct)
    {
        try
        {
            await _storageService.DeleteObjectAsync(request.ObjectName, ct).ConfigureAwait(false);
            _logger.LogInformation("Deleted export object {ObjectName}", request.ObjectName);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete export object {ObjectName}", request.ObjectName);
            return false;
        }
    }
}
