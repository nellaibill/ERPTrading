using System.Net;
using System.Net.Http.Json;
using TextileErp.Application.Accounts;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>EasyBilling Staff books each approved month's salary here, once, and only with the shared key.</summary>
[Collection("api")]
public class StaffLinkTests(ApiFixture api)
{
    private async Task<HttpResponseMessage> SendAsync(object body, string? key = StaffLinkKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "staff-link/salary") { Content = JsonContent.Create(body, options: Json) };
        if (key is not null) req.Headers.Add("X-Link-Key", key);
        return await api.NewClient().SendAsync(req);
    }

    private Task<decimal> BookedAsync() => api.ScalarAsync<decimal>(
        "SELECT coalesce(sum(amount), 0) FROM vouchers WHERE reference = 'SALARY 2026-11' AND status = 'Posted'");

    [DbFact]
    public async Task A_month_salary_is_booked_once_replaced_when_sent_again_and_cancelled_when_reopened()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(new StaffSalaryRequest("2026-11", 20000, 10000, 3), key: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(new StaffSalaryRequest("2026-11", 20000, 10000, 3), key: "wrong")).StatusCode);

        var first = (await (await SendAsync(new StaffSalaryRequest("2026-11", 20000, 10000, 3))).Content.ReadFromJsonAsync<StaffSalaryResult>(Json))!;
        Assert.Equal(2, first.Vouchers.Count);                       // one paid in cash, one by bank
        Assert.Equal(30000m, await BookedAsync());

        var again = (await (await SendAsync(new StaffSalaryRequest("2026-11", 20000, 10000, 3))).Content.ReadFromJsonAsync<StaffSalaryResult>(Json))!;
        Assert.Equal(first.Vouchers, again.Vouchers);                 // the same figures: nothing new
        Assert.Equal(30000m, await BookedAsync());

        await SendAsync(new StaffSalaryRequest("2026-11", 25000, 10000, 3));
        Assert.Equal(35000m, await BookedAsync());                   // replaced, not added

        var reopened = (await (await SendAsync(new StaffSalaryRequest("2026-11", 0, 0, 3))).Content.ReadFromJsonAsync<StaffSalaryResult>(Json))!;
        Assert.Empty(reopened.Vouchers);
        Assert.Equal(0m, await BookedAsync());
    }
}
