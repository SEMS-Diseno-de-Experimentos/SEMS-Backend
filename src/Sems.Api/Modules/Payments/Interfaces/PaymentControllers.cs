using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sems.Api.Modules.Payments.Application;
using Sems.Api.Shared.Http;
using Sems.Api.Shared.Security;
using static Sems.Api.Modules.Payments.Interfaces.PaymentResources;

namespace Sems.Api.Modules.Payments.Interfaces;

/// <summary>Charges and payment sessions.</summary>
[ApiController]
[Route("api/v1/payments")]
[Tags("Payments")]
public sealed class PaymentController : ControllerBase
{
    private readonly PaymentCommandService _commands;
    private readonly PaymentQueryService _queries;

    public PaymentController(PaymentCommandService commands, PaymentQueryService queries)
    {
        _commands = commands;
        _queries = queries;
    }

    /// <summary>Charges a saved card.</summary>
    [HttpPost("process")]
    public async Task<ActionResult<ProcessPaymentResponse>> Process(
        [FromBody] ProcessPaymentRequest request)
    {
        var result = await _commands.ProcessAsync(Guid.Parse(request.SubscriptionId),
            User.MustBeSelf(request.UserId), Guid.Parse(request.PaymentMethodId), request.Amount,
            request.Currency, request.PaymentMethod);

        var body = new ProcessPaymentResponse(PaymentResponse.From(result.Payment),
            result.Invoice is null ? null : InvoiceResponse.From(result.Invoice));

        return StatusCode(StatusCodes.Status201Created, body);
    }

    /// <summary>
    /// Opens a Stripe Checkout session.
    ///
    /// <para>Returns the URL the web application must redirect to. Card details
    /// are entered on Stripe's page, never in SEMS.</para>
    /// </summary>
    [HttpPost("checkout-session")]
    public async Task<CheckoutSessionResponse> CreateCheckoutSession(
        [FromBody] CreateCheckoutRequest request)
    {
        Guid? subscriptionId = string.IsNullOrWhiteSpace(request.SubscriptionId)
            ? null : Guid.Parse(request.SubscriptionId);

        var session = await _commands.CreateCheckoutSessionAsync(User.MustBeSelf(request.UserId),
            subscriptionId, request.PlanName, request.Amount, request.Currency,
            request.SuccessUrl, request.CancelUrl,
            Guid.TryParse(request.PlanId, out var plan) ? plan : null);

        return new CheckoutSessionResponse(session.SessionId, session.Url);
    }

    /// <summary>A user's payments.</summary>
    [HttpGet("user/{userId:guid}")]
    public async Task<List<PaymentResponse>> ByUser(Guid userId) =>
        (await _queries.PaymentsByUserAsync(User.MustBeSelf(userId)))
        .Select(PaymentResponse.From).ToList();

    /// <summary>Payments of a subscription.</summary>
    /// <remarks>
    /// De quien es la suscripcion lo sabe el modulo de suscripciones, pero no
    /// hace falta preguntarselo: cada cobro guarda a quien se le hizo, asi que
    /// la respuesta se comprueba contra si misma.
    /// </remarks>
    [HttpGet("subscription/{subscriptionId:guid}")]
    public async Task<List<PaymentResponse>> BySubscription(Guid subscriptionId)
    {
        var cobros = await _queries.PaymentsBySubscriptionAsync(subscriptionId);
        var llamante = User.CallerId();
        foreach (var cobro in cobros)
        {
            AccessGuards.MustOwn(llamante, cobro.UserId);
        }
        return cobros.Select(PaymentResponse.From).ToList();
    }

    /// <summary>Gets a payment by its identifier.</summary>
    [HttpGet("{paymentId:guid}")]
    public async Task<PaymentResponse> ById(Guid paymentId)
    {
        var cobro = await _queries.PaymentByIdAsync(paymentId);
        AccessGuards.MustOwn(User.CallerId(), cobro.UserId);
        return PaymentResponse.From(cobro);
    }
}

/// <summary>Payment methods saved by the user.</summary>
[ApiController]
[Route("api/v1/payment-methods")]
[Tags("Payment Methods")]
public sealed class PaymentMethodController : ControllerBase
{
    private readonly PaymentMethodCommandService _commands;
    private readonly PaymentQueryService _queries;

    public PaymentMethodController(PaymentMethodCommandService commands, PaymentQueryService queries)
    {
        _commands = commands;
        _queries = queries;
    }

    /// <summary>Saves a payment method.</summary>
    [HttpPost]
    public async Task<ActionResult<PaymentMethodResponse>> Register(
        [FromBody] RegisterPaymentMethodRequest request)
    {
        var method = await _commands.RegisterAsync(User.MustBeSelf(request.UserId), request.Type,
            request.StripePaymentMethodId, request.IsDefault);
        return StatusCode(StatusCodes.Status201Created, PaymentMethodResponse.From(method));
    }

    /// <summary>A user's payment methods.</summary>
    [HttpGet("user/{userId:guid}")]
    public async Task<List<PaymentMethodResponse>> ByUser(Guid userId) =>
        (await _queries.MethodsByUserAsync(User.MustBeSelf(userId)))
        .Select(PaymentMethodResponse.From).ToList();

    /// <summary>Marks a payment method as the default one.</summary>
    [HttpPut("{paymentMethodId:guid}/default")]
    public async Task<PaymentMethodResponse> SetDefault(Guid paymentMethodId)
    {
        await DebeSerSuyoAsync(paymentMethodId);
        return PaymentMethodResponse.From(await _commands.SetDefaultAsync(paymentMethodId));
    }

    /// <summary>Deletes a payment method.</summary>
    [HttpDelete("{paymentMethodId:guid}")]
    public async Task<IActionResult> Delete(Guid paymentMethodId)
    {
        // Borrar la tarjeta de otro no le da acceso a nada, pero le deja la
        // cuenta sin forma de pagar la siguiente factura.
        await DebeSerSuyoAsync(paymentMethodId);
        await _commands.DeleteAsync(paymentMethodId);
        return NoContent();
    }

    private async Task DebeSerSuyoAsync(Guid paymentMethodId) =>
        AccessGuards.MustOwn(User.CallerId(),
            (await _queries.MethodByIdAsync(paymentMethodId)).UserId);
}

/// <summary>Invoices issued for each completed charge.</summary>
[ApiController]
[Route("api/v1/invoices")]
[Tags("Invoices")]
public sealed class InvoiceController : ControllerBase
{
    private readonly PaymentQueryService _queries;

    public InvoiceController(PaymentQueryService queries) => _queries = queries;

    /// <summary>Gets an invoice by its identifier.</summary>
    /// <remarks>
    /// La factura no guarda al usuario: guarda el cobro, y el cobro si. Por eso
    /// la propiedad se resuelve a traves de el.
    /// </remarks>
    [HttpGet("{invoiceId:guid}")]
    public async Task<InvoiceResponse> ById(Guid invoiceId)
    {
        var factura = await _queries.InvoiceByIdAsync(invoiceId);
        await DebeSerDelCobroAsync(factura.PaymentId);
        return InvoiceResponse.From(factura);
    }

    /// <summary>Invoice associated with a payment.</summary>
    [HttpGet("payment/{paymentId:guid}")]
    public async Task<InvoiceResponse> ByPayment(Guid paymentId)
    {
        await DebeSerDelCobroAsync(paymentId);
        return InvoiceResponse.From(await _queries.InvoiceByPaymentAsync(paymentId));
    }

    private async Task DebeSerDelCobroAsync(Guid paymentId) =>
        AccessGuards.MustOwn(User.CallerId(),
            (await _queries.PaymentByIdAsync(paymentId)).UserId);
}

/// <summary>
/// Punto de entrada de los avisos de Stripe.
///
/// <para>El cuerpo se lee como texto crudo a proposito: la verificacion de firma
/// se calcula sobre los bytes exactos que envio Stripe, y cualquier
/// deserializacion intermedia los alteraria y haria fallar la comprobacion.</para>
/// </summary>
[ApiController]
// Stripe no manda JWT: este endpoint se autentica verificando la firma del
// cuerpo. Pedirle sesion haria que los webhooks nunca llegasen.
[AllowAnonymous]
[Route("api/v1/webhooks")]
[Tags("Webhooks")]
public sealed class StripeWebhookController : ControllerBase
{
    private readonly WebhookCommandService _webhooks;

    public StripeWebhookController(WebhookCommandService webhooks) => _webhooks = webhooks;

    /// <summary>Receives a Stripe event.</summary>
    [HttpPost("stripe")]
    public async Task<IActionResult> HandleStripe()
    {
        var signature = Request.Headers["Stripe-Signature"].ToString();
        if (string.IsNullOrWhiteSpace(signature))
        {
            return BadRequest(new { error = "missing Stripe-Signature header" });
        }

        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync();

        var processed = await _webhooks.HandleStripeAsync(payload, signature);

        // Siempre 200: un duplicado no es un error y responder otra cosa haria
        // que Stripe siguiera reintentando indefinidamente.
        return Ok(new { received = true, processed });
    }
}
