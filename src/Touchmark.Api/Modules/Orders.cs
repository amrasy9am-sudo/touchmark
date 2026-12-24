using Microsoft.EntityFrameworkCore;
using Touchmark.Api.Platform;
using Touchmark.Domain;

namespace Touchmark.Api.Modules;

public static class Orders
{
    public sealed record NewLine(string Item, string? Unit, decimal Quantity, decimal UnitPrice);
    public sealed record NewOrder(Guid SupplierId, string? CostCentre, DateOnly? NeededBy, NewLine[] Lines);
    public sealed record CloseBody(string Reason);
    public sealed record CountLine(Guid OrderLineId, decimal Received, decimal Refused, string? Reason);
    public sealed record ReceiptBody(Guid OrderId, CountLine[] Lines, string? Note, string ClientKey);

    private const string Balance = """
        select l.id, l.line_no, l.item, l.unit, l.quantity, l.unit_price, l.order_id,
          coalesce((select sum(g.received) from goods_receipt_line g where g.tenant_id = l.tenant_id and g.order_line_id = l.id), 0) as received,
          coalesce((select sum(x.quantity) from invoice_line x join invoice i on i.tenant_id = x.tenant_id and i.id = x.invoice_id where x.tenant_id = l.tenant_id and x.order_line_id = l.id and i.state <> 'rejected' and substr(i.mark, 4, 1) = '1'), 0) as billed
        from purchase_order_line l
        """;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/orders", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant); var prices = !me.Is("storekeeper");
            var rows = await tx.Rows($"""
                with b as ({Balance})
                select o.id, o.number, o.placed_on, o.needed_by, o.state, s.name as supplier, sum(b.quantity * b.unit_price)::numeric(18,2) as ordered, sum(least(b.received, b.quantity) * b.unit_price)::numeric(18,2) as received, sum(b.billed * b.unit_price)::numeric(18,2) as billed,
                  sum(b.quantity) as quantity, sum(b.received) as received_quantity, count(*) as lines, string_agg(b.item, ', ' order by b.line_no) as what
                from purchase_order o join supplier s on s.tenant_id = o.tenant_id and s.id = o.supplier_id join b on b.order_id = o.id group by o.tenant_id, o.id, s.name order by o.placed_on desc, o.number desc limit 60
                """);
            if (!prices) foreach (var r in rows) { r.Remove("ordered"); r.Remove("received"); r.Remove("billed"); }
            return rows;
        }).Needs(Can.SeeOrders);

        api.MapGet("/orders/{id:guid}", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant); var prices = !me.Is("storekeeper");
            var o = await tx.Must("select o.id, o.number, o.placed_on, o.needed_by, o.state, o.cost_centre, o.close_reason, s.name as supplier, s.id as supplier_id, r.name as raised_by, a.name as approved_by from purchase_order o join supplier s on s.tenant_id = o.tenant_id and s.id = o.supplier_id left join app_user r on r.tenant_id = o.tenant_id and r.id = o.raised_by left join app_user a on a.tenant_id = o.tenant_id and a.id = o.approved_by where o.id = @id", new { id }, "This order");
            var lines = await tx.Rows(Balance + " where l.order_id = @id order by l.line_no", new { id });
            if (!prices) foreach (var l in lines) { l.Remove("unitPrice"); l.Remove("billed"); }
            return new
            {
                order = o, lines,
                receipts = await tx.Rows("select g.id, g.number, g.received_at, g.note, u.name as by, (select string_agg(trim(to_char(l.received, 'FM999,999,990.####'), '.') || ' ' || p.item || case when l.refused > 0 then ', ' || trim(to_char(l.refused, 'FM999,999,990.####'), '.') || ' refused' else '' end, '; ' order by p.line_no) from goods_receipt_line l join purchase_order_line p on p.tenant_id = l.tenant_id and p.id = l.order_line_id where l.tenant_id = g.tenant_id and l.receipt_id = g.id) as what from goods_receipt g left join app_user u on u.tenant_id = g.tenant_id and u.id = g.received_by where g.order_id = @id order by g.received_at", new { id }),
                invoices = prices ? await tx.Rows("select i.id, i.number, i.total, i.state, i.mark, i.received_at from invoice i where upper(i.order_number) = upper(@n) and i.supplier_id = @s order by i.received_at", new { n = o.Get<string>("number"), s = o.Get<Guid>("supplierId") }) : [],
            };
        }).Needs(Can.SeeOrders);

        api.MapPost("/orders", async (NewOrder b, HttpContext http, Db db) =>
        {
            var me = http.Me();
            if (b.Lines is not { Length: > 0 and <= 100 } || b.Lines.Any(l => string.IsNullOrWhiteSpace(l.Item) || l.Quantity <= 0 || l.UnitPrice < 0)) throw Problem.Invalid("Each line needs an item, a quantity above zero and a price.");
            await using var tx = await db.For(me.Tenant);
            await tx.Must("select id from supplier where id = @s and state <> 'blocked'", new { s = b.SupplierId }, "This supplier");
            await tx.Run("select pg_advisory_xact_lock(hashtextextended(@tenant::text, 3))");
            var n = await tx.Value<int?>("select max(substr(number, 4)::int) from purchase_order where number ~ '^PO-[0-9]+$'") ?? 1000; var number = $"PO-{n + 1}"; 
            var order = new PurchaseOrder
            {
                Number = number, SupplierId = b.SupplierId, State = "waiting_approval", RaisedBy = me.Id, NeededBy = b.NeededBy, PlacedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8)),
                CostCentre = string.IsNullOrWhiteSpace(b.CostCentre) ? "General stock" : b.CostCentre.Trim(),
                Lines = [.. b.Lines.Select((l, n) => new PurchaseOrderLine { LineNo = n + 1, Item = l.Item.Trim(), Unit = string.IsNullOrWhiteSpace(l.Unit) ? "unit" : l.Unit.Trim(), Quantity = l.Quantity, UnitPrice = l.UnitPrice })],
            };
            tx.Ef.Orders.Add(order); await tx.Ef.SaveChangesAsync(); var id = order.Id;
            await tx.Write(me.Name, "Raised an order", number, new { total = b.Lines.Sum(l => Money.Sen(l.Quantity * l.UnitPrice)) });
            await tx.Commit(); return Results.Created($"/orders/{id}", new { id, number });
        }).Needs(Can.EditOrders);

        api.MapPost("/orders/{id:guid}/approve", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var o = await tx.Must("select o.number, o.raised_by, o.state, (select sum(quantity * unit_price) from purchase_order_line l where l.tenant_id = o.tenant_id and l.order_id = o.id)::numeric(18,2) as total from purchase_order o where o.id = @id for update of o", new { id }, "This order");
            if (o.Get<string>("state") != "waiting_approval") throw Problem.Conflict("ORDER_CHANGED", "This order is not waiting for approval.");
            if (o["raisedBy"] is Guid by && by == me.Id) throw Problem.Refused("You raised this order, so another approver has to decide.");
            var rules = await tx.ActiveRules(); var role = Domain.Approvals.Authority.BandFor(o.Get<decimal>("total"), rules.Bands).Roles[0];
            if (Domain.Approvals.Authority.Rank(me.Role) < Domain.Approvals.Authority.Rank(role)) throw Problem.Refused("This value is above your approval limit.");
            var order = await tx.Ef.Orders.SingleAsync(x => x.Id == id);
            (order.State, order.ApprovedBy) = ("sent", me.Id); await tx.Ef.SaveChangesAsync();
            await tx.RecheckHeld("The order was approved", order: id);
            await tx.Write(me.Name, "Approved an order", o.Get<string>("number"), new { total = o.Get<decimal>("total") }); await tx.Commit(); return new { ok = true };
        }).Needs(Can.Approve);

        api.MapPost("/orders/{id:guid}/close", async (Guid id, CloseBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Reason)) throw Problem.Invalid("Say why in one sentence.");
            if (!me.Is("finance_manager")) throw Problem.Refused("Only the finance manager can close an order.");
            await using var tx = await db.For(me.Tenant);
            var n = await tx.Value<string>("update purchase_order set state = 'closed', close_reason = @r where id = @id and state = 'sent' returning number", new { id, r = b.Reason.Trim() }) ?? throw Problem.Conflict("ORDER_CHANGED", "This order is not open.");
            await tx.Write(me.Name, "Closed an order, " + b.Reason.Trim(), n); await tx.Commit(); return new { ok = true };
        }).Needs(Can.EditOrders);

        api.MapPost("/goods-receipts", async (ReceiptBody b, HttpContext http, Db db) =>
        {
            var me = http.Me();
            if (b.ClientKey is not { Length: >= 8 and <= 64 }) throw Problem.Invalid("The request needs a key.");
            if (b.Lines is not { Length: > 0 } || b.Lines.Any(l => l.Received < 0 || l.Refused < 0) || b.Lines.All(l => l.Received == 0 && l.Refused == 0)) throw Problem.Invalid("Count at least one item.");
            await using var tx = await db.For(me.Tenant);
            // A tablet that was offline may send the same count twice. The second one changes nothing.
            if (await tx.One("select number from goods_receipt where client_key = @ClientKey", new { b.ClientKey }) is { } again) return Results.Ok(new { number = again.Get<string>("number"), repeated = true });
            var o = await tx.Must("select id, number, state from purchase_order where id = @OrderId for update", new { b.OrderId }, "This order");
            if (o.Get<string>("state") != "sent") throw Problem.Conflict("ORDER_CHANGED", $"{o.Get<string>("number")} is not open for goods.");
            var lines = (await tx.Rows(Balance + " where l.order_id = @OrderId", new { b.OrderId })).ToDictionary(l => l.Get<Guid>("id"));
            foreach (var l in b.Lines)
            {
                var x = lines.GetValueOrDefault(l.OrderLineId) ?? throw Problem.NotFound("This order line");
                if (x.Get<decimal>("received") + l.Received > x.Get<decimal>("quantity")) throw Problem.Invalid($"That is more than ordered. {Money.Quantity(x.Get<decimal>("quantity") - x.Get<decimal>("received"))} still to come.", x.Get<string>("item"));
            }
            await tx.Run("select pg_advisory_xact_lock(hashtextextended(@tenant::text, 5))");
            var number = $"GRN-{(await tx.Value<int?>("select max(substr(number, 5)::int) from goods_receipt where number ~ '^GRN-[0-9]+$'") ?? 0) + 1:0000}"; 
            tx.Ef.Receipts.Add(new GoodsReceipt
            {
                Number = number, OrderId = b.OrderId, ReceivedBy = me.Id, Note = b.Note?.Trim() is { Length: > 0 } t ? t : null, ClientKey = b.ClientKey,
                Lines = [.. b.Lines.Select(l => new GoodsReceiptLine { OrderLineId = l.OrderLineId, Received = l.Received, Refused = l.Refused, Reason = l.Reason })],
            });
            await tx.Ef.SaveChangesAsync();
            await tx.RecheckHeld($"{number} was recorded", order: b.OrderId);
            await tx.Write(me.Name, $"Received goods on {o.Get<string>("number")}", number, new { lines = b.Lines.Select(l => new { item = lines[l.OrderLineId].Get<string>("item"), l.Received, l.Refused }) });
            var woke = await tx.Rows("select number, mark, state from invoice where upper(order_number) = upper(@n) and state = 'waiting_approval' and exists (select from invoice_event e where e.tenant_id = invoice.tenant_id and e.invoice_id = invoice.id and e.title = 'Every check passes now' and e.at > now() - interval '5 seconds')", new { n = o.Get<string>("number") });
            await tx.Commit(); return Results.Ok(new { number, passed = woke });
        }).Needs(Can.ReceiveGoods);
    }
}
