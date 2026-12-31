namespace Nexora.Purchasing.Domain;

/// <summary>A Purchasing document that published an accounting event and records the Accounting Engine's answer (bill, payment, return, karigar metal document, job-work receipt, fine-gold settlement).</summary>
public interface IAccountingAnswered
{
    void AccountingCompleted(Guid journalId, string journalNumber);

    void AccountingFailed(string reasonCode, string message);
}
