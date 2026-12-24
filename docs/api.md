# API

Base address `/api/v1`. JSON in and out. 71 addresses, and each one names a permission or is marked open. A test fails if one does not.

## Conventions

- **Sign-in** is a cookie, `__Host-touchmark`: HTTP only, secure, same-site.
- **Every change** needs the header `X-Touchmark: 1`. A form on another site cannot send it.
- **Amounts are text**, such as `"1200.00"`, because a JavaScript number cannot hold every amount exactly.
- **Versions.** Corrections and decisions name the version they were made on. An old one is refused with 409.
- **Limits.** 300 requests a minute for each session, 20 uploads a minute, and a cap on starting demo companies.

### Errors

Problem Details (RFC 9457), with a sentence for people, a code for software and a reference that is also in the server log:

```json
{
  "type": "/problems/invoice-changed",
  "title": "This invoice changed while you were looking at it.",
  "detail": "Look at the new version before you decide.",
  "status": 409,
  "code": "INVOICE_CHANGED",
  "reference": "5D21A9"
}
```

### Try it

```bash
API=http://localhost:5080/api/v1
curl -c jar -X POST $API/demo/start -H 'X-Touchmark: 1' -H 'Content-Type: application/json' -d '{"role":"clerk"}'
```

The cookie is marked secure, so `curl` sends it back only over HTTPS. In a browser, `localhost` counts as secure.

## Entry, session and passkeys

| | Address | Permission | What it does |
|---|---|---|---|
| `GET` | `/ping` | open | Is the server up? |
| `POST` | `/demo/start` | open | Prepares a private company and signs in |
| `POST` | `/demo/become` | any person | Changes to another person in the same company |
| `GET` | `/me` | any person | Who am I, what may I do |
| `POST` | `/auth/sign-out` | any person | Ends the session |
| `POST` | `/auth/passkey/register-options` | any person | Challenge for a new passkey |
| `POST` | `/auth/passkey/register` | any person | Checks and keeps a new passkey |
| `POST` | `/auth/passkey/options` | any person | Challenge for a decision |

## Documents

| | Address | Permission | What it does |
|---|---|---|---|
| `POST` | `/documents` | `edit_invoices` | Uploads one file. Answers 202 at once |
| `POST` | `/documents/sample/{kind}` | `edit_invoices` | Adds a sample page: clean, short, bank, copy, sums, scan or instructions |
| `GET` | `/documents` | `edit_invoices` | Latest files and their results |
| `GET` | `/documents/{id}/pages/{page}` | `see_invoices` | A page as redrawn by the server |
| `GET` | `/documents/{id}/original` | `see_invoices` | The original, as a download |

## Invoices and holds

| | Address | Permission | What it does |
|---|---|---|---|
| `GET` | `/today` | `see_invoices` | Counts, what to do first, due amounts |
| `GET` | `/invoices` | `see_invoices` | List with `state`, `q`, `supplier`, `before` |
| `GET` | `/invoices/{id}` | `see_invoices` | One invoice with lines, sides, history and order |
| `PATCH` | `/invoices/{id}/fields` | `edit_invoices` | Corrects fields or lines of a known version |
| `POST` | `/invoices/{id}/confirm` | `edit_invoices` | Ends the reading and runs the checks |
| `POST` | `/invoices/{id}/link-order` | `edit_invoices` | Links an order of this supplier |
| `POST` | `/invoices/{id}/link-line` | `edit_invoices` | Links a line, and remembers it |
| `POST` | `/invoices/{id}/not-a-copy` | `edit_invoices` | A person says these are different |
| `POST` | `/invoices/{id}/credit` | `edit_invoices` | Records a credit note |
| `POST` | `/invoices/{id}/reject` | `edit_invoices` | Rejects with a reason |
| `POST` | `/invoices/{id}/notes` | `see_invoices` | Adds a note |
| `GET` | `/exceptions` | `see_invoices` | What is on hold |
| `POST` | `/exceptions/{id}/next-step` | `edit_invoices` | Records the next step |
| `POST` | `/exceptions/{id}/assign` | `edit_invoices` | Changes the owner |

## Approvals and exports

| | Address | Permission | What it does |
|---|---|---|---|
| `GET` | `/approvals` | `approve` | What this person may decide |
| `POST` | `/approvals/{id}/decision` | `approve` | Approves or rejects an exact version |
| `POST` | `/approvals/{id}/undo` | `approve` | Takes an approval back within 60 seconds |
| `POST` | `/approvals/{id}/question` | `approve` | Asks accounts a question |
| `POST` | `/questions/{id}/answer` | `edit_invoices` | Answers it |
| `GET` | `/exports` | `export` | Next and earlier batches |
| `POST` | `/exports` | `export` | Makes a batch |
| `GET` | `/exports/{id}/file` | `export` | The CSV file |
| `POST` | `/exports/{id}/received` | `export` | Accounting has it |

## Orders and goods

| | Address | Permission | What it does |
|---|---|---|---|
| `GET` | `/orders` | `see_orders` | Orders, without prices for the storekeeper |
| `GET` | `/orders/{id}` | `see_orders` | One order and its trail |
| `POST` | `/orders` | `edit_orders` | Raises an order |
| `POST` | `/orders/{id}/approve` | `approve` | Approves it. Never by the person who raised it |
| `POST` | `/orders/{id}/close` | `edit_orders` | Closes the balance with a reason |
| `POST` | `/goods-receipts` | `receive_goods` | Records a count. The same `clientKey` is recorded once |

## Suppliers and bank changes

| | Address | Permission | What it does |
|---|---|---|---|
| `GET` | `/suppliers` | `see_suppliers` | Suppliers and how often they pass first time |
| `GET` | `/suppliers/{id}` | `see_suppliers` | One supplier, accounts and the bank change |
| `POST` | `/suppliers` | `edit_suppliers` | Adds one |
| `POST` | `/suppliers/{id}/block` | `verify_bank` | Stops payments |
| `POST` | `/suppliers/{id}/unblock` | `verify_bank` | Allows them again |
| `POST` | `/invoices/{id}/bank-change` | `see_invoices` | Opens a bank change from an invoice |
| `POST` | `/bank-changes/{id}/call` | `verify_bank` | Step 1 |
| `POST` | `/bank-changes/{id}/evidence` | `edit_suppliers` | Step 2 |
| `POST` | `/bank-changes/{id}/agree` | `verify_bank` | Step 3, by a second person |
| `POST` | `/bank-changes/{id}/cancel` | `verify_bank` | Keeps the old account |
| `POST` | `/bank-changes/{id}/fraud` | `verify_bank` | Refuses the account and rejects the invoice |

## Insight, audit, people, rules, health

| | Address | Permission | What it does |
|---|---|---|---|
| `GET` | `/insight` | `see_insight` | Flow, savings, time |
| `GET` | `/insight/accuracy` | `see_insight` | Reading against what was confirmed |
| `GET` | `/audit` | `see_audit` | Entries with `q` and `before` |
| `POST` | `/audit/verify` | `see_audit` | Checks the whole chain |
| `GET` | `/audit/export` | `see_audit` | Entries and seals for an auditor |
| `POST` | `/demo/tamper` | `see_audit` | Demo only: changes an entry behind the app’s back |
| `POST` | `/demo/untamper` | `see_audit` | Demo only: puts it back |
| `POST` | `/demo/skip-wait/{id}` | `see_suppliers` | Demo only: moves the 24 hours forward |
| `GET` | `/people` | `see_people` | People and cover |
| `POST` | `/people` | `manage_people` | Invites someone |
| `POST` | `/people/{id}/end` | `manage_people` | Ends access at once |
| `POST` | `/delegations` | `manage_people` | Sets away cover |
| `GET` | `/rules` | `see_rules` | Versions |
| `POST` | `/rules/drafts` | `propose_rules` | Saves a draft |
| `GET` | `/rules/trial` | `see_rules` | The draft on the last 90 days |
| `POST` | `/rules/agree` | `agree_rules` | Puts it in force. Never by the proposer |
| `GET` | `/health/summary` | `see_health` | Speed, jobs, reader |
| `POST` | `/jobs/{id}/retry` | `see_health` | Tries a stuck job again |

## Roles

| Permission | Accounts clerk | Storekeeper | Finance manager | Finance director | Managing director | Administrator | Auditor |
|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `see_invoices` | ● |  | ● | ● | ● |  | ● |
| `edit_invoices` | ● |  | ● |  |  |  |  |
| `see_orders` | ● | ● | ● | ● | ● |  | ● |
| `edit_orders` | ● |  | ● |  |  |  |  |
| `see_suppliers` | ● |  | ● | ● | ● |  | ● |
| `edit_suppliers` | ● |  | ● |  |  |  |  |
| `export` | ● |  | ● |  |  |  |  |
| `see_insight` | ● |  | ● | ● | ● |  |  |
| `receive_goods` |  | ● |  |  |  |  |  |
| `approve` |  |  | ● | ● | ● |  |  |
| `verify_bank` |  |  | ● | ● |  |  |  |
| `see_audit` |  |  | ● | ● | ● | ● | ● |
| `see_rules` |  |  | ● | ● | ● | ● |  |
| `propose_rules` |  |  | ● |  |  | ● |  |
| `agree_rules` |  |  |  | ● |  |  |  |
| `see_people` |  |  |  |  |  | ● |  |
| `manage_people` |  |  |  |  |  | ● |  |
| `see_health` |  |  |  |  |  | ● |  |

Value limits, own work and the bank change have further rules of their own. See [workflow.md](workflow.md#approval).
