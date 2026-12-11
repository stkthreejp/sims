using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.ClaimsHandlers;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

public class ClaimsHandlerService : IClaimsHandlerService
{
    private readonly DbContext _db;

    public ClaimsHandlerService(DbContext db) => _db = db;

    public async Task<IReadOnlyList<ClaimsHandlerDto>> GetAllAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var query = _db.Set<ClaimsHandler>().AsNoTracking().Where(h => !h.IsDeleted);
        if (!includeInactive)
            query = query.Where(h => h.IsActive);

        var handlers = await query.OrderBy(h => h.Name).ToListAsync(ct);
        var assignments = await AssignmentQuery().ToListAsync(ct);
        var byHandler = assignments.ToLookup(a => a.ClaimsHandlerId);

        return handlers
            .Select(h => Map(h, byHandler[h.Id].Select(MapAssignment).ToList()))
            .ToList();
    }

    public async Task<Result<ClaimsHandlerDto>> CreateAsync(UpsertClaimsHandlerRequest request, CancellationToken ct = default)
    {
        var error = ValidateHandler(request);
        if (error is not null)
            return Result<ClaimsHandlerDto>.Failure(error.Value.Code, error.Value.Message);

        var handler = new ClaimsHandler();
        Apply(handler, request);
        _db.Set<ClaimsHandler>().Add(handler);
        await _db.SaveChangesAsync(ct);
        return Result<ClaimsHandlerDto>.Success(Map(handler, []));
    }

    public async Task<Result<ClaimsHandlerDto>> UpdateAsync(Guid id, UpsertClaimsHandlerRequest request, CancellationToken ct = default)
    {
        var handler = await _db.Set<ClaimsHandler>().FirstOrDefaultAsync(h => h.Id == id && !h.IsDeleted, ct);
        if (handler is null)
            return Result<ClaimsHandlerDto>.Failure("NOT_FOUND", "Claims handler not found.");

        var error = ValidateHandler(request);
        if (error is not null)
            return Result<ClaimsHandlerDto>.Failure(error.Value.Code, error.Value.Message);

        Apply(handler, request);
        handler.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var assignments = await AssignmentQuery().Where(a => a.ClaimsHandlerId == id).ToListAsync(ct);
        return Result<ClaimsHandlerDto>.Success(Map(handler, assignments.Select(MapAssignment).ToList()));
    }

    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var handler = await _db.Set<ClaimsHandler>().FirstOrDefaultAsync(h => h.Id == id && !h.IsDeleted, ct);
        if (handler is null)
            return Result<bool>.Failure("NOT_FOUND", "Claims handler not found.");

        var inUse = await _db.Set<ClaimsHandlerAssignment>().AnyAsync(a => a.ClaimsHandlerId == id && !a.IsDeleted, ct);
        if (inUse)
            return Result<bool>.Failure("IN_USE", "Remove this handler's program assignments before deleting it.");

        handler.IsDeleted = true;
        handler.DeletedAt = DateTime.UtcNow;
        handler.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    public async Task<IReadOnlyList<ClaimsHandlerAssignmentDto>> GetAssignmentsAsync(CancellationToken ct = default)
    {
        var rows = await AssignmentQuery().ToListAsync(ct);
        return rows
            .OrderBy(a => a.ProgramConfiguration?.Name ?? "~")
            .ThenBy(a => a.Carrier?.Name ?? "~")
            .ThenBy(a => a.LineOfBusiness.HasValue ? (int)a.LineOfBusiness.Value : int.MaxValue)
            .ThenBy(a => a.State ?? "~")
            .Select(MapAssignment)
            .ToList();
    }

    public async Task<Result<ClaimsHandlerAssignmentDto>> CreateAssignmentAsync(UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct = default)
    {
        var error = await ValidateAssignmentAsync(request, ct);
        if (error is not null)
            return Result<ClaimsHandlerAssignmentDto>.Failure(error.Value.Code, error.Value.Message);

        var assignment = new ClaimsHandlerAssignment();
        ApplyAssignment(assignment, request);
        _db.Set<ClaimsHandlerAssignment>().Add(assignment);
        await _db.SaveChangesAsync(ct);
        return Result<ClaimsHandlerAssignmentDto>.Success(MapAssignment(await AssignmentQuery().SingleAsync(a => a.Id == assignment.Id, ct)));
    }

    public async Task<Result<ClaimsHandlerAssignmentDto>> UpdateAssignmentAsync(Guid id, UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct = default)
    {
        var assignment = await _db.Set<ClaimsHandlerAssignment>().FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted, ct);
        if (assignment is null)
            return Result<ClaimsHandlerAssignmentDto>.Failure("NOT_FOUND", "Claims handler assignment not found.");

        var error = await ValidateAssignmentAsync(request, ct);
        if (error is not null)
            return Result<ClaimsHandlerAssignmentDto>.Failure(error.Value.Code, error.Value.Message);

        ApplyAssignment(assignment, request);
        assignment.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<ClaimsHandlerAssignmentDto>.Success(MapAssignment(await AssignmentQuery().SingleAsync(a => a.Id == id, ct)));
    }

    public async Task<Result<bool>> DeleteAssignmentAsync(Guid id, CancellationToken ct = default)
    {
        var assignment = await _db.Set<ClaimsHandlerAssignment>().FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted, ct);
        if (assignment is null)
            return Result<bool>.Failure("NOT_FOUND", "Claims handler assignment not found.");

        assignment.IsDeleted = true;
        assignment.DeletedAt = DateTime.UtcNow;
        assignment.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    public async Task<ClaimsHandler?> ResolveAsync(Guid? programId, Guid carrierId, PolicyLineOfBusiness lineOfBusiness, string? state, DateOnly asOf, CancellationToken ct = default)
    {
        var normalizedState = string.IsNullOrWhiteSpace(state) ? null : state.Trim().ToUpperInvariant();
        var candidates = await _db.Set<ClaimsHandlerAssignment>()
            .AsNoTracking()
            .Include(a => a.ClaimsHandler)
            .Where(a => !a.IsDeleted && a.IsActive
                && !a.ClaimsHandler.IsDeleted && a.ClaimsHandler.IsActive
                && (a.ProgramConfigurationId == null || a.ProgramConfigurationId == programId)
                && (a.CarrierId == null || a.CarrierId == carrierId)
                && (a.LineOfBusiness == null || a.LineOfBusiness == lineOfBusiness)
                && (a.State == null || a.State == normalizedState)
                && (a.EffectiveDate == null || a.EffectiveDate <= asOf)
                && (a.ExpirationDate == null || a.ExpirationDate > asOf))
            .ToListAsync(ct);

        return SelectMostSpecific(candidates)?.ClaimsHandler;
    }

    /// <summary>Program outranks carrier, carrier outranks line, line outranks state.</summary>
    public static ClaimsHandlerAssignment? SelectMostSpecific(IEnumerable<ClaimsHandlerAssignment> candidates)
        => candidates
            .OrderByDescending(a => (a.ProgramConfigurationId.HasValue ? 8 : 0)
                + (a.CarrierId.HasValue ? 4 : 0)
                + (a.LineOfBusiness.HasValue ? 2 : 0)
                + (a.State != null ? 1 : 0))
            .ThenByDescending(a => a.EffectiveDate ?? DateOnly.MinValue)
            .ThenByDescending(a => a.UpdatedAt)
            .FirstOrDefault();

    private IQueryable<ClaimsHandlerAssignment> AssignmentQuery()
        => _db.Set<ClaimsHandlerAssignment>()
            .AsNoTracking()
            .Where(a => !a.IsDeleted)
            .Include(a => a.ClaimsHandler)
            .Include(a => a.ProgramConfiguration)
            .Include(a => a.Carrier);

    private static (string Code, string Message)? ValidateHandler(UpsertClaimsHandlerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ("NAME_REQUIRED", "Claims handler name is required.");
        if (!string.IsNullOrWhiteSpace(request.State) && request.State.Trim().Length != 2)
            return ("STATE_INVALID", "State must be a two-letter code.");
        return null;
    }

    private async Task<(string Code, string Message)?> ValidateAssignmentAsync(UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct)
    {
        if (request.ExpirationDate.HasValue && request.EffectiveDate.HasValue && request.ExpirationDate.Value < request.EffectiveDate.Value)
            return ("INVALID_DATE_RANGE", "Expiration date cannot be before effective date.");
        if (!string.IsNullOrWhiteSpace(request.State) && request.State.Trim().Length != 2)
            return ("STATE_INVALID", "State must be a two-letter code.");

        if (!await _db.Set<ClaimsHandler>().AnyAsync(h => h.Id == request.ClaimsHandlerId && !h.IsDeleted, ct))
            return ("HANDLER_NOT_FOUND", "Claims handler not found.");
        if (request.CarrierId.HasValue && !await _db.Set<Carrier>().AnyAsync(c => c.Id == request.CarrierId.Value && !c.IsDeleted, ct))
            return ("CARRIER_NOT_FOUND", "Carrier not found.");
        if (request.ProgramConfigurationId.HasValue && !await _db.Set<ProgramConfiguration>().AnyAsync(p => p.Id == request.ProgramConfigurationId.Value && !p.IsDeleted, ct))
            return ("PROGRAM_NOT_FOUND", "Program not found.");
        return null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Apply(ClaimsHandler handler, UpsertClaimsHandlerRequest request)
    {
        handler.Name = request.Name.Trim();
        handler.ContactName = Clean(request.ContactName);
        handler.Phone = Clean(request.Phone);
        handler.TollFreePhone = Clean(request.TollFreePhone);
        handler.Fax = Clean(request.Fax);
        handler.Email = Clean(request.Email);
        handler.Website = Clean(request.Website);
        handler.AddressLine1 = Clean(request.AddressLine1);
        handler.AddressLine2 = Clean(request.AddressLine2);
        handler.City = Clean(request.City);
        handler.State = Clean(request.State)?.ToUpperInvariant();
        handler.ZipCode = Clean(request.ZipCode);
        handler.ReportingInstructions = Clean(request.ReportingInstructions);
        handler.Notes = Clean(request.Notes);
        handler.IsActive = request.IsActive;
    }

    private static void ApplyAssignment(ClaimsHandlerAssignment assignment, UpsertClaimsHandlerAssignmentRequest request)
    {
        assignment.ClaimsHandlerId = request.ClaimsHandlerId;
        assignment.ProgramConfigurationId = request.ProgramConfigurationId;
        assignment.CarrierId = request.CarrierId;
        assignment.LineOfBusiness = request.LineOfBusiness;
        assignment.State = Clean(request.State)?.ToUpperInvariant();
        assignment.IsActive = request.IsActive;
        assignment.EffectiveDate = request.EffectiveDate;
        assignment.ExpirationDate = request.ExpirationDate;
        assignment.Notes = Clean(request.Notes);
    }

    private static ClaimsHandlerDto Map(ClaimsHandler h, IReadOnlyList<ClaimsHandlerAssignmentDto> assignments) => new(
        h.Id, h.Name, h.ContactName, h.Phone, h.TollFreePhone, h.Fax, h.Email, h.Website,
        h.AddressLine1, h.AddressLine2, h.City, h.State, h.ZipCode,
        h.ReportingInstructions, h.Notes, h.IsActive, assignments);

    private static ClaimsHandlerAssignmentDto MapAssignment(ClaimsHandlerAssignment a) => new(
        a.Id, a.ClaimsHandlerId, a.ClaimsHandler.Name,
        a.ProgramConfigurationId, a.ProgramConfiguration?.Name,
        a.CarrierId, a.Carrier?.Name,
        a.LineOfBusiness, a.State, a.IsActive,
        a.EffectiveDate, a.ExpirationDate, a.Notes);
}
