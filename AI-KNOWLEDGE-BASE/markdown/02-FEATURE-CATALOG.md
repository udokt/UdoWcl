# UdoWcl — Feature Catalog (Marketing)

> RAG note: Representative subset (Phase 1). Two features are fully worked in business terms to validate the template. No technical detail.

---

## Feature: FEAT-001 Earn Points by Scanning a Receipt

**Purpose:**
Lets a customer earn loyalty points automatically by scanning the receipt from a real purchase.

**Who can use it:** Members (customers).

**Where:** Mobile app.

**How it works (customer view):**
1. The customer makes a purchase in a participating store.
2. The customer opens the app and scans the receipt.
3. The platform checks the receipt is genuine and eligible.
4. Points are calculated from the retailer's rules and added to the balance instantly.

**What it delivers:**
Effortless rewards with no manual entry, encouraging customers to return and scan every purchase.

**Fraud protection built in:**
- Points are only awarded from validated receipts.
- Each receipt can be used only once (duplicates are rejected).
- A daily limit caps how many receipts a customer can submit.
- A separate daily limit caps very low-value receipts.
- Receipts that are too old are rejected.
- Receipts from blacklisted businesses are blocked.
- Only purchases from registered stores qualify.

**What the retailer can configure:**
- Points earned per euro spent and per litre of fuel.
- Minimum receipt value to earn.
- Maximum receipts per day.
- How old a receipt may be.
- Low-value receipt daily limit and threshold.
- Rounding of earned points.

**What happens on success:**
Points are credited and visible immediately; the customer moves closer to rewards and higher tiers.

**What happens on failure:**
The customer is told why (for example already used, too old, over the daily limit, or not an eligible store) and no points are given.

**Related features:** FEAT-002 (Redeem Rewards), Loyalty Tiers, Bonuses.

**Confidence: Confirmed**

---

## Feature: FEAT-002 Redeem Points for Rewards and Coupons

**Purpose:**
Lets a customer exchange accumulated points for rewards or discount coupons.

**Who can use it:** Members (customers).

**Where:** Mobile app.

**How it works (customer view):**
1. The customer browses available rewards in the app.
2. The customer chooses a reward and confirms redemption.
3. Points are deducted and a coupon or reward is issued.

**What it delivers:**
A satisfying pay-off that keeps customers engaged and coming back.

**Protection built in:**
- Redemption is protected against accidental double-spending, so points can never be deducted twice for the same action.
- A customer must have at least the minimum points required before redeeming.

**What the retailer can configure:**
- Minimum points needed to redeem.
- Redemption increments (step size).
- The value of each point.
- The catalogue of rewards and coupons on offer.

**What happens on success:**
The reward or coupon is issued and the points balance is reduced accordingly.

**What happens on failure:**
If the customer does not have enough points, redemption is declined and the balance is unchanged.

**Related features:** FEAT-001 (Earn Points), Special Offers, Loyalty Tiers.

**Confidence: Confirmed**

---

## Remaining Features (to be fully worked in Phase 2)
FEAT-003 Join and Sign In (one-time code); FEAT-004 Points Earning Rules; FEAT-005 Loyalty Tiers; FEAT-006 Targeted Campaigns and Results; FEAT-007 Special Offers; FEAT-008 In-App Promotions; FEAT-009 Consent Management; FEAT-010 Account Deletion; FEAT-011 Welcome and Birthday Bonuses; FEAT-012 Programme Configuration; FEAT-013 Store and Multi-Brand Management.
**Status: Planned**
