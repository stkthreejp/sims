using SIMS.Application.Common;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Services;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class ClaimsHandlerTests
{
    [Fact]
    public void SelectMostSpecific_ProgramAssignmentBeatsCarrierWideDefault()
    {
        var programId = Guid.NewGuid();
        var carrierId = Guid.NewGuid();
        var sedgwick = new ClaimsHandler { Name = "Sedgwick" };
        var davies = new ClaimsHandler { Name = "Davies" };
        var ipg = new ClaimsHandler { Name = "IPG" };

        var carrierWide = new ClaimsHandlerAssignment { ClaimsHandler = sedgwick, CarrierId = carrierId };
        var carrierLine = new ClaimsHandlerAssignment { ClaimsHandler = davies, CarrierId = carrierId, LineOfBusiness = PolicyLineOfBusiness.AutoPhysicalDamage };
        var programLine = new ClaimsHandlerAssignment { ClaimsHandler = ipg, ProgramConfigurationId = programId, LineOfBusiness = PolicyLineOfBusiness.AutoPhysicalDamage };

        Assert.Same(ipg, ClaimsHandlerService.SelectMostSpecific([carrierWide, carrierLine, programLine])!.ClaimsHandler);
        Assert.Same(davies, ClaimsHandlerService.SelectMostSpecific([carrierWide, carrierLine])!.ClaimsHandler);
        Assert.Null(ClaimsHandlerService.SelectMostSpecific([]));
    }

    [Fact]
    public void AddClaimsHandler_FillsContactFieldsAndAddress()
    {
        var data = new DocumentMergeData();
        ProposalMergeData.AddClaimsHandler(data, new ClaimsHandler
        {
            Name = "Davies",
            Phone = "800-555-0100",
            Email = "claims@example.com",
            AddressLine1 = "1 Main St",
            AddressLine2 = "Suite 2",
            City = "Atlanta",
            State = "GA",
            ZipCode = "30301",
        });

        Assert.Equal("Davies", data.Values["Claims.HandlerName"]);
        Assert.Equal("800-555-0100", data.Values["Claims.PhoneDisplay"]);
        Assert.Equal("claims@example.com", data.Values["Claims.EmailDisplay"]);
        Assert.Equal("1 Main St, Suite 2", data.Values["Claims.AddressDisplay1"]);
        Assert.Equal("Atlanta, GA 30301", data.Values["Claims.AddressDisplay2"]);
    }

    [Fact]
    public void AddClaimsHandler_UsesNeutralWordingWhenNoHandlerAssigned()
    {
        var data = new DocumentMergeData();
        ProposalMergeData.AddClaimsHandler(data, null);

        Assert.Equal(ProposalMergeData.ClaimsFallbackName, data.Values["Claims.HandlerName"]);
        Assert.Equal(ProposalMergeData.ClaimsFallbackContact, data.Values["Claims.PhoneDisplay"]);
        Assert.Equal("Reporting details are issued", data.Values["Claims.AddressDisplay1"]);
        Assert.Equal("with the policy documents", data.Values["Claims.AddressDisplay2"]);
    }
}
