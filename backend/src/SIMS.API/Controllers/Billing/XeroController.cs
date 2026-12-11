using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities.Accounting;
using SIMS.Infrastructure.Data;

namespace SIMS.API.Controllers.Billing;

[ApiController]
[Route("api/v1/billing/xero")]
[Authorize(Policy = AppPermissions.AccountingManage)]
public class XeroController : ControllerBase
{
    private readonly IXeroTokenService _tokens;
    private readonly IXeroApiClient _api;
    private readonly ApplicationDbContext _db;

    public XeroController(IXeroTokenService tokens, IXeroApiClient api, ApplicationDbContext db)
    {
        _tokens = tokens;
        _api = api;
        _db = db;
    }

    /// <summary>Returns Xero connection status and the pending sync retry queue.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct)
    {
        var connected = await _tokens.IsConnectedAsync(ct);

        var pending = await _db.PendingJournalSyncs
            .Include(p => p.Rollup)
            .Where(p => p.TenantId == 1 && p.Status != "Done" && p.Rollup!.DriverType == "Xero")
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id,
                p.RollupId,
                Period = $"{p.Rollup!.PeriodYear}-{p.Rollup.PeriodMonth:D2}",
                p.Status,
                p.AttemptCount,
                p.NextRetryAt,
                p.LastError,
                p.CreatedAt,
            })
            .ToListAsync(ct);

        return Ok(new { connected, pending });
    }

    /// <summary>Returns the Xero chart of accounts for GL mapping setup.</summary>
    [HttpGet("accounts")]
    [Authorize(Policy = AppPermissions.AccountingAdmin)]
    public async Task<IActionResult> GetAccounts(CancellationToken ct)
    {
        if (!await _tokens.IsConnectedAsync(ct))
            return BadRequest(new { ErrorCode = "XERO_NOT_CONNECTED", ErrorMessage = "Xero is not connected." });

        try
        {
            var accounts = await _api.GetChartOfAccountsAsync(ct);
            return Ok(accounts);
        }
        catch (Exception ex)
        {
            return BadRequest(new { ErrorCode = "XERO_ERROR", ErrorMessage = ex.Message });
        }
    }

    /// <summary>
    /// Lists every active SIMS ledger account with the Xero account code it posts to
    /// (null when unmapped). Journals that touch an unmapped account fail to sync.
    /// </summary>
    [HttpGet("mappings")]
    public async Task<IActionResult> GetMappings(CancellationToken ct)
    {
        var accounts = await _db.Set<LedgerAccount>()
            .Where(a => a.TenantId == 1 && a.IsActive)
            .OrderBy(a => a.InternalCode)
            .Select(a => new { a.Id, a.InternalCode, a.ExternalLabel, a.AccountType })
            .ToListAsync(ct);

        var maps = await _db.Set<GlAccountMap>()
            .Where(m => m.TenantId == 1 && m.ExternalSystem == XeroSystem && m.IsActive)
            .ToDictionaryAsync(m => m.LedgerAccountId, m => m.ExternalId, ct);

        return Ok(accounts.Select(a => new XeroAccountMappingDto(
            a.Id, a.InternalCode, a.ExternalLabel, a.AccountType,
            maps.TryGetValue(a.Id, out var code) ? code : null)));
    }

    /// <summary>Sets (or clears, when xeroAccountCode is blank) the Xero account for one SIMS account.</summary>
    [HttpPut("mappings/{ledgerAccountId:int}")]
    [Authorize(Policy = AppPermissions.AccountingAdmin)]
    public async Task<IActionResult> SetMapping(int ledgerAccountId, [FromBody] SetXeroAccountMappingRequest req, CancellationToken ct)
    {
        var account = await _db.Set<LedgerAccount>()
            .FirstOrDefaultAsync(a => a.Id == ledgerAccountId && a.TenantId == 1, ct);
        if (account == null)
            return NotFound(new { ErrorCode = "NOT_FOUND", ErrorMessage = "Ledger account not found." });

        var code = req.XeroAccountCode?.Trim();
        if (code is { Length: > 100 })
            return BadRequest(new { ErrorCode = "INVALID_CODE", ErrorMessage = "Xero account code is too long." });

        var map = await _db.Set<GlAccountMap>()
            .FirstOrDefaultAsync(m => m.LedgerAccountId == ledgerAccountId && m.ExternalSystem == XeroSystem, ct);

        if (string.IsNullOrEmpty(code))
        {
            if (map != null) _db.Set<GlAccountMap>().Remove(map);
        }
        else if (map == null)
        {
            _db.Set<GlAccountMap>().Add(new GlAccountMap
            {
                LedgerAccountId = ledgerAccountId,
                ExternalSystem = XeroSystem,
                ExternalId = code,
                IsActive = true,
            });
        }
        else
        {
            map.ExternalId = code;
            map.IsActive = true;
        }

        await _db.SaveChangesAsync(ct);

        return Ok(new XeroAccountMappingDto(
            account.Id, account.InternalCode, account.ExternalLabel, account.AccountType,
            string.IsNullOrEmpty(code) ? null : code));
    }

    private const string XeroSystem = "Xero";
}

public record XeroAccountMappingDto(
    int LedgerAccountId, string InternalCode, string Label, string AccountType, string? XeroAccountCode);

public record SetXeroAccountMappingRequest(string? XeroAccountCode);
