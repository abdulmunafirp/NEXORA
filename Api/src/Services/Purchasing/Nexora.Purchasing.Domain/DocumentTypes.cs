namespace Nexora.Purchasing.Domain;

/// <summary>Numbered document types of Purchasing: the <c>document_type</c> of a gapless sequence and the <c>{TYPE}</c> number token.</summary>
public static class DocumentTypes
{
    public const string PurchaseBill = "PurchaseBill";
    public const string SupplierPayment = "SupplierPayment";
    public const string PurchaseReturn = "PurchaseReturn";
    public const string JobOrder = "JobOrder";
    public const string MetalIssue = "MetalIssue";
    public const string MetalReturn = "MetalReturn";
    public const string JobReceipt = "JobReceipt";
    public const string MetalSettlement = "MetalSettlement";
}
