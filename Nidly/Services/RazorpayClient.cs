using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Nidly.Services
{
    public sealed class RazorpayClient(HttpClient httpClient, IConfiguration configuration)
    {
        private readonly string? keyId = configuration["RAZORPAY_KEY_ID"];
        private readonly string? keySecret = configuration["RAZORPAY_KEY_SECRET"];

        public bool IsTestModeConfigured =>
            !string.IsNullOrWhiteSpace(keyId)
            && keyId.StartsWith("rzp_test_", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(keySecret);

        public string KeyId => IsTestModeConfigured
            ? keyId!
            : throw new InvalidOperationException(
                "Set a Razorpay test key ID and secret using RAZORPAY_KEY_ID and RAZORPAY_KEY_SECRET.");

        public async Task<string> CreateOrderAsync(
            decimal amountInRupees,
            string receipt,
            CancellationToken cancellationToken = default)
        {
            EnsureTestMode();
            var amountInPaiseDecimal = checked(amountInRupees * 100m);
            if (amountInPaiseDecimal < 100m
                || amountInPaiseDecimal != decimal.Truncate(amountInPaiseDecimal))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(amountInRupees),
                    "A Razorpay order must be at least 100 paise and use whole paise.");
            }

            var amountInPaise = checked(decimal.ToInt64(amountInPaiseDecimal));
            using var request = new HttpRequestMessage(HttpMethod.Post, "orders")
            {
                Content = JsonContent.Create(new
                {
                    amount = amountInPaise,
                    currency = "INR",
                    receipt
                })
            };
            AddAuthorization(request);

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new RazorpayApiException(
                    $"Razorpay could not create the test order (HTTP {(int)response.StatusCode}).");
            }

            var order = await response.Content.ReadFromJsonAsync<OrderResponse>(cancellationToken);
            return !string.IsNullOrWhiteSpace(order?.Id)
                ? order.Id
                : throw new RazorpayApiException("Razorpay returned an order without an ID.");
        }

        public bool VerifyPaymentSignature(string orderId, string paymentId, string signature)
        {
            if (!IsTestModeConfigured || signature.Length != 64)
            {
                return false;
            }

            byte[] suppliedSignature;
            try
            {
                suppliedSignature = Convert.FromHexString(signature);
            }
            catch (FormatException)
            {
                return false;
            }

            var signedPayload = Encoding.UTF8.GetBytes($"{orderId}|{paymentId}");
            var expectedSignature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(keySecret!), signedPayload);
            return CryptographicOperations.FixedTimeEquals(expectedSignature, suppliedSignature);
        }

        public async Task<bool> IsCapturedPaymentForOrderAsync(
            string paymentId,
            string orderId,
            CancellationToken cancellationToken = default)
        {
            EnsureTestMode();
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"payments/{Uri.EscapeDataString(paymentId)}");
            AddAuthorization(request);

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new RazorpayApiException(
                    $"Razorpay could not verify the test payment (HTTP {(int)response.StatusCode}).");
            }

            var payment = await response.Content.ReadFromJsonAsync<PaymentResponse>(cancellationToken);
            return payment is { Captured: true, Status: "captured" }
                && string.Equals(payment.OrderId, orderId, StringComparison.Ordinal);
        }

        private void EnsureTestMode()
        {
            if (!IsTestModeConfigured)
            {
                throw new InvalidOperationException(
                    "Razorpay test mode is not configured. Set RAZORPAY_KEY_ID (rzp_test_...) and RAZORPAY_KEY_SECRET.");
            }
        }

        private void AddAuthorization(HttpRequestMessage request)
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{keyId}:{keySecret}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }

        private sealed record OrderResponse([property: JsonPropertyName("id")] string? Id);

        private sealed record PaymentResponse(
            [property: JsonPropertyName("order_id")] string? OrderId,
            [property: JsonPropertyName("status")] string? Status,
            [property: JsonPropertyName("captured")] bool Captured);
    }
}
