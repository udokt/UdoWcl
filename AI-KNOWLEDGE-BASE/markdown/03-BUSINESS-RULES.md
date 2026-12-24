# UdoWcl — Business Rules (Marketing)

> RAG note: Rules that govern how the programme behaves, written in business terms. These explain fairness, fraud prevention and configurability. No technical detail. Each rule is self-contained.

## Fraud Prevention & Receipt Integrity

### BR-001 Only Genuine Receipts Earn Points
Points are only awarded when a receipt is validated against official receipt data. This prevents fake or altered receipts from earning rewards.
**Configurable:** No (always enforced).
**Confidence: Confirmed**

### BR-002 A Receipt Can Be Used Only Once
Each receipt earns points a single time. Re-submitting the same receipt is rejected as a duplicate.
**Configurable:** No (always enforced).
**Confidence: Confirmed**

### BR-003 Purchases Must Come From Registered Stores
Points are only awarded for purchases at stores that belong to the retailer's programme. Receipts from unregistered points of sale are rejected.
**Configurable:** Store registration is managed by the retailer.
**Confidence: Confirmed**

### BR-004 Daily Receipt Limit
A customer can submit only a limited number of receipts per day, preventing abuse and bulk gaming of the programme.
**Configurable:** Yes — maximum receipts per day. Can be lifted for specific trusted members.
**Confidence: Confirmed**

### BR-005 Low-Value Receipt Daily Limit
There is a separate, stricter daily limit on very low-value receipts, stopping customers from splitting purchases to farm points.
**Configurable:** Yes — low-value threshold and daily count.
**Confidence: Confirmed**

### BR-006 Old Receipts Are Rejected
Receipts older than an allowed age cannot earn points. A separate, often longer window applies to receipts from before the customer joined.
**Configurable:** Yes — maximum receipt age, and age allowed before registration.
**Confidence: Confirmed**

### BR-007 Blacklisted Businesses Are Blocked
Receipts linked to blacklisted tax numbers are rejected, keeping fraudulent or disallowed merchants out of the programme.
**Configurable:** Yes — the retailer maintains the blacklist.
**Confidence: Confirmed**

### BR-008 Minimum Purchase Value to Earn
A minimum receipt value can be required before points are earned.
**Configurable:** Yes — minimum receipt value.
**Confidence: Inferred**

## Points Earning

### BR-020 Rule-Based Earning
Points are calculated from the retailer's earning rules, which can differ for fuel (per litre) and general purchases (per amount spent), and can be prioritised.
**Configurable:** Yes — earning rules and rates.
**Confidence: Confirmed**

### BR-021 Rounding of Points
Earned points are rounded according to the retailer's preference (round up or round down).
**Configurable:** Yes — rounding mode.
**Confidence: Confirmed**

### BR-022 Fair Issuance Limit
Point issuance to a single customer is limited within a short rolling window, protecting against automated abuse.
**Configurable:** Inferred limit.
**Confidence: Inferred**

### BR-023 Complete, Trustworthy Points History
Every points change — earning, bonuses, redemptions and expiry — is recorded as a complete history, so a customer's balance can always be explained and audited.
**Configurable:** No (always enforced).
**Confidence: Confirmed**

## Redemption

### BR-030 Minimum Points to Redeem
A customer must hold at least a minimum number of points before they can redeem.
**Configurable:** Yes — minimum points to redeem.
**Confidence: Confirmed**

### BR-031 Redemption Increments
Redemptions happen in defined steps set by the retailer.
**Configurable:** Yes — redemption step.
**Confidence: Inferred**

### BR-032 No Double-Spending
The platform guarantees points can never be deducted twice for the same redemption, even if a request is repeated.
**Configurable:** No (always enforced).
**Confidence: Confirmed**

## Tiers & Expiry

### BR-040 Tier Progression
Customers move between loyalty tiers based on their activity, using either lifetime totals or a recent rolling window. Upgrades and downgrades can be automatic.
**Configurable:** Yes — tier thresholds and automatic upgrade/downgrade.
**Confidence: Confirmed**

### BR-041 Points Expiry
Points can expire after a set period, encouraging timely redemption and controlling reward liability.
**Configurable:** Yes — expiry policy and duration.
**Confidence: Confirmed**

## Privacy & Consent

### BR-050 Consent Is Respected Per Channel
Marketing is only sent on channels the customer has agreed to (SMS, email, Viber), and consent can be changed at any time.
**Configurable:** By the customer.
**Confidence: Confirmed**

### BR-051 Consent History Is Preserved
Every consent change is recorded, providing a clear, auditable trail of what the customer agreed to and when.
**Configurable:** No (always enforced).
**Confidence: Confirmed**

### BR-052 Account Deletion With Proper Data Handling
Customers can request account deletion; the platform removes personal data appropriately while retaining the minimum proof needed to show consent was properly handled.
**Configurable:** Governed by privacy policy.
**Confidence: Confirmed**

## Governance

### BR-060 Programme Changes Are Audited
Changes to core programme settings (earning rules, tiers, reward scheme) are automatically recorded, so retailers can distinguish real customer behaviour from rule changes.
**Configurable:** No (always enforced).
**Confidence: Confirmed**
