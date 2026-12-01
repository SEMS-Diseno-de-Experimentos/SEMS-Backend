using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sems.Api.Modules.Payments.Application;
using Sems.Api.Modules.Payments.Domain.Repositories;
using Sems.Api.Modules.Payments.Domain.Services;
using Sems.Api.Shared.Errors;
using Sems.Api.Shared.Events;
using Xunit;

namespace Sems.Api.Tests.Payments;

/// <summary>Quien fija el monto de un checkout de plan: el catalogo, no el navegador.</summary>
public class CheckoutPricingTests
{
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly IPlanCatalog _planes = Substitute.For<IPlanCatalog>();
    private readonly PaymentCommandService _service;
    private static readonly Guid Pro = Guid.NewGuid();

    public CheckoutPricingTests()
    {
        _provider.CreateCheckoutSessionAsync(Arg.Any<CreateCheckoutSessionRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(new CheckoutSessionResult("cs_test", "https://checkout"));
        _planes.PlanForSaleAsync(Pro, Arg.Any<CancellationToken>())
            .Returns(new IPlanCatalog.PlanPrice(Pro, "Pro", 79.90, "PEN"));
        _service = new PaymentCommandService(Substitute.For<IPaymentRepository>(),
            Substitute.For<IPaymentMethodRepository>(), Substitute.For<IInvoiceRepository>(),
            _provider, new PaymentStatusMapper(), Substitute.For<IDomainEventBus>(),
            NullLogger<PaymentCommandService>.Instance, _planes);
    }

    [Fact]
    public async Task CreateCheckoutSessionAsync_Plan_ChargesTheCatalogPriceNotTheRequestedAmount()
    {
        await _service.CreateCheckoutSessionAsync(Guid.NewGuid(), null, "Pro", amount: 1,
            "PEN", "https://ok", "https://ko", Pro);

        await _provider.Received(1).CreateCheckoutSessionAsync(
            Arg.Is<CreateCheckoutSessionRequest>(r => r.Amount == 79.90 && r.PlanId == Pro.ToString()),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateCheckoutSessionAsync_PlanNotForSale_ThrowsNotFound()
    {
        var error = await Assert.ThrowsAsync<AppException>(() => _service.CreateCheckoutSessionAsync(
            Guid.NewGuid(), null, null, 0, null, "https://ok", "https://ko", Guid.NewGuid()));

        Assert.Equal(ErrorCode.NOT_FOUND, error.Code);
    }
}
