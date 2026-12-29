# Basket Implementation Plan (v4, final)

Store what was bought on each receipt, group products into categories, and earn points by line instead of only by receipt total.

## Status

| Phase | Content | Status |
|---|---|---|
| 1a | Receipt and fuel fixes | Implemented |
| 1b | Store receipt lines and product names (no effect on points) | Implemented; Off by default |
| 2 | Product categories | Not started |
| 2b | AI category suggestions | Not started; depends on a manual trial |
| 3a | Earning by category | Not started |
| 4 | Campaign filters by category | Not started |
| 3b | On-demand extras | Not started |

Implementation proceeds without further receipt samples. A provider is switched on for category earning only after real receipts from it have been checked.

### Progress note (2026-12-29)

**Done alongside the plan:** company isolation enforced on every endpoint; Qivos and data-migration tools removed; Greek text lost in the split restored (member, POS, redemptions and home pages, and the initial legal text).

**Next step:** Phase 2, product categories.

**Decided:** operators can still edit the shared legal texts, as today.

**Open:**
- Agree the privacy policy text and retention period before line capture is turned on for real members.
- A database created before 2026-12-29 still holds the damaged legal text. Recreate it, or re-enter the text in the legal editor.
- `UdoWcl.MobileApp/Pages/LoginPage.xaml`: six OTP triggers compare with a damaged character (`U+FFFD`) while the view model sends `U+00B7`, so the placeholder dot style is never applied.

## Agreed decisions

- AADE receipts have no lines. They keep earning as they do today.
- Business invoices earn by line exactly like retail receipts.
- One bonus per receipt, from the highest-priority rule that was applied.
- Two different fuels on one receipt each earn under their own rule (Phase 3a).
- `Receipt.QrUrl` is kept for accounting, with restricted access.
- Product names are stored once per company, not once per store.
- AI may suggest a category; a person approves it.
- A person's category choice overrides keyword matches, including a false exclusion match. A product placed in an excluded category always earns 0.

## Phase 1a: Receipt and fuel fixes

- **Document types.** S1 accepts sales invoices (1.x), service invoices (2.x) and retail receipts (11.1, 11.2, 11.3, 11.5). Epsilon and Parochos refuse only recognised credit notes (5.1, 5.2, 11.4, UBL 381). ESKAP refuses titles containing "Πιστωτικ". An unreadable Epsilon/Parochos document type is accepted and logged.
- **Missing data.** S1, Epsilon and Parochos refuse receipts without a VAT number or date, or with a total of zero or less. A missing MARK is `QrParseError` on S1 and `ReceiptNotSent` on Epsilon/Parochos.
- **Fuel detection.** Fuel lines are the ones whose description exactly matches the company's fuel list. Litres come from those lines only, wherever they are on the receipt. Without a fuel list, the previous behaviour is kept.
- **Two fuels.** ESKAP refuses the receipt. Other providers count the first fuel until Phase 3a.
- **Branch serials.** The issuers that need a branch suffix come from `ReceiptProviders:EpsilonBranchVats`, not from code. Existing serial formats are unchanged.
- **Test data.** Fixtures use made-up identifiers.

Known limit until Phase 3a: a receipt with fuel and shop items earns on the fuel only, if a per-litre rule applies.

## Phase 1b: Store lines and product names

No points change in this phase.

**Data**
- `ReceiptLine`: belongs to a receipt and is deleted with it. Holds line number, product name reference, quantity, unit, net, VAT and gross amounts where the provider gives them.
- `Receipt`: document type, line count, lines status (`None`, `Reconciled`, `Unreconciled`).
- Product name list: one entry per company and normalised name, reused by every receipt. The store is known from the receipt, so it is not repeated here. No counters are updated during a scan; usage is calculated from the lines.
- Two simultaneous scans of the same new name must never cause a valid receipt to be refused.
- Generic names (such as "ITEMS" or a department name) stay uncategorised. Store-specific overrides are added only if a real need appears.

**Amounts**
- Epsilon and Parochos line amounts are net of VAT; the document total is gross.
- S1 amounts come from the tax view only, not the printable view.
- Lines are `Reconciled` when they match the receipt total within 1 cent per line, minimum 2 cents.
- Unreconciled lines are stored but never cause a refusal.

**Capture setting** (per company, on `RewardScheme`, audited)

| Mode | Effect |
|---|---|
| Off (default) | No lines or product names are stored, only the receipt's document type. Use for pharmacies and other sensitive trades. |
| WithoutDescriptions | Amounts only. The product name list is not filled. |
| Full | Lines and product names are stored. |

**Privacy and operations**
- `HardDeleteAsync` and `DeletionPurgeJob` delete the member's lines.
- A daily job deletes lines older than the company's retention period (1 to 60 months, counted from the receipt date). Capture cannot be turned on without a period. The receipt and the product names stay.
- Names containing personal or sensitive data can be removed from the product list. Only a hash of the name is kept, so later scans do not add it again.
- The privacy policy and retention period must be agreed before capture is enabled for real members.
- A coverage view shows how many receipts have lines and how many reconcile, per provider.

## Phase 2: Product categories

- Flat list of categories per company. A category has one or more rules: keyword, prefix, suffix or contains.
- Matching works on words and ignores accents, case and Greek/Latin lookalike letters.
- A category can be marked **Excluded from earning**.
- A category in use cannot be deleted, only deactivated.
- The category is copied onto the line when the receipt is scanned, so later changes do not rewrite history.
- New configuration entities are added to `AuditedEntities`.

**Which category wins**
1. A person's choice, or an approved suggestion
2. Exclusion keywords
3. Other keywords
4. Uncategorised: the general rule applies

**Screens:** products sorted by sales, bulk assign, rule tester, removal of names, export and import. The export also allows an AI trial by hand before anything is built.

Not included for now: rules by item code and rules by store.

## Phase 2b: AI category suggestions

Built only if the manual trial gives good results. Try it first on synthetic or approved names.

- Runs in batches per company, never during a scan.
- Must choose from the company's own list or answer "not sure".
- A person approves. Suggestions for excluded categories are reviewed one by one.
- Only product names and category names are sent. No members, receipts, stores or prices.
- Requires a data processing agreement, EU processing and no training on the data.
- Each assignment records its source (keyword, AI, person) and who approved it.

## Phase 3a: Earning by category

**When it applies**
- Opt-in per company and per provider. S1 starts switched off.
- Only complete, reconciled receipts. Every other receipt earns as it does today.
- Unexplained discounts, fees or missing lines are not rounding differences, so those receipts are not earned by line.

**How each line earns**

| Line | Rule |
|---|---|
| Excluded category | 0 points |
| Fuel | Per litre, per fuel |
| Category with a rule | Per euro, category rule |
| Anything else | Per euro, general rule |

- Each line uses one rule.
- Points are rounded once per receipt, then split across the ledger rows.
- `MinReceiptValueEuro` applies to the whole receipt.
- The per-receipt cap applies to the total.

**Example.** Rules: 1 point per litre of diesel, 1 point per euro in general, 2 points per euro for car care, tobacco excluded.

| Line | Points |
|---|---|
| 30 L diesel | 30 |
| Car care €12.60 | 25.2 |
| Coffee €3.90 | 3.9 |
| Tobacco €5.00 | 0 |
| **Total, rounded once** | **59** |

**Implementation**
- The calculation is a pure `BasketPointsCalculator` with no database access, so it can also be used for forecasts.
- `ApplyDeltaAsync` is called once per rule. The `Value` of these rows must not overlap.
- The tier check runs once, after the last row, and includes the current award.
- Offers limited to a fuel use that fuel's litres only.
- The receipts list shows every rule that was applied.
- Campaign reports must not mix category spend with whole-receipt spend.
- The mobile app's grouped history ships first, so members see one entry per receipt.

## Phase 4: Campaign filters

- Typed category filters on `CampaignFilterDto`, for example "bought car care in the last 60 days".
- A member without line data is **unknown**, not "did not buy". The audience preview shows how many are unknown.

## Phase 3b: On demand

Points per item, spend thresholds, stamp cards, basket offers, a basket report service, and a new campaign `MeasurementVersion`. Final campaign results are never recalculated.

## Limits to explain to customers

- Exclusions cannot work on AADE receipts, unreconciled receipts or products that match no category.
- The fuel list must be complete. A fuel missing from it counts as a shop item with 0 litres.
- Get legal advice before awarding points on tobacco or alcohol.
