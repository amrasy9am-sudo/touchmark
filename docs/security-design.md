# Security

Paying a false invoice is the risk this product exists for, so the defences follow the money.

## What could go wrong, and what stops it

| Threat | Defence |
|---|---|
| A supplier's email is taken over and the bank account changes | Every invoice is compared with the account we verified. A new one needs a call to the number we already hold, evidence, a second person and 24 hours |
| One person enters and approves | Anyone who entered or corrected an invoice is refused as its approver, on the server |
| Someone changes a record later | Audit entries form a hash chain. The app's role cannot update or delete them, and verification names the exact entry |
| One company reads another's data | Forced row-level security under roles that cannot bypass it. Two demo companies trying to reach each other are part of the tests |
| A page gives orders to software | Page text is data. No check reads it, and the attempt is written in the history |
| A dangerous file | The type comes from the content. Tools run as separate processes with limits on time, memory, file size and open files, an empty environment and a private folder |
| A stolen session | Random 32-byte token, kept only as a hash. The cookie is HTTP only, secure and same-site. Ending access ends sessions at once |
| Another website sends requests | Same-site cookie and a required header |
| Code injected in a page | Strict content policy: scripts only from our own address, none inline |
| Two approvals at the same moment | The invoice row is locked and the version is checked |
| A formula hidden in the export | Cells that start like a formula are made harmless |

## Bank account numbers

- Encrypted with AES-256-GCM. The company is part of the sealed data, so a row copied to another company cannot be opened.
- Compared through a keyed fingerprint (HMAC-SHA-256) that includes the company.
- Shown by the last four digits, in lists, history and the audit trail.
- Painted over before a page could go to a vision model. If an account is mentioned but cannot be placed, nothing is sent.

## Passkeys

The server checks the challenge, the exact site, that the person was verified on the device, the ES256 signature and the counter. A challenge works once and ends after a few minutes. Once a person has a passkey, approvals and bank changes need it.

In the demo, a person without a passkey may confirm with a button. The record then says "demo confirmation", so it can never be mistaken for the real thing.

## The audit chain

```
seal(n) = SHA-256( seal(n−1) + length-prefixed sequence, time, actor, action, record, detail )
```

Lengths come first, so text cannot slide from one field to the next unnoticed. An action and its entry are saved in one transaction: both or neither.

What it cannot do: someone who controls the whole database could rebuild the entire chain. Exporting it regularly to an auditor, which the page offers, is what closes that gap.

## Limits

There is no virus scanner and no separate network for the page tools. Demo visitors are asked for nothing personal, and everything they do is deleted after two hours. Please do not upload real invoices.
