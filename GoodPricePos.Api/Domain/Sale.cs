namespace GoodPricePos.Api.Domain
{
    public class Sale
    {
        public int Id { get; set; }
        public DateTime OccurredUtc { get; set; } = DateTime.UtcNow;
        public decimal Total { get; set; }
        public List<SaleLine> Lines { get; set; } = new();
    }
    public class SaleLine
    {
        public int Id { get; set; }
        public int SaleId { get; set; }
        public Sale Sale { get; set; } = default!;
        public int StockItemId { get; set; }
        public string Name { get; set; } = default!;
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal LineTotal => Quantity * UnitPrice;
    }


}
