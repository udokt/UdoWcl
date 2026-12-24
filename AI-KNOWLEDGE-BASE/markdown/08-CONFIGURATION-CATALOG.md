# UdoWcl — Configuration Catalog (Marketing)

> RAG note: The business settings a retailer can adjust, in plain language. These are levers, not code. Each row explains what it does and what it affects.

## Earning Settings
| Setting | What It Does | Affects |
|---|---|---|
| Points per euro | How many points a customer earns per euro spent | Reward generosity, programme cost |
| Points per litre | How many points earned per litre of fuel | Fuel loyalty economics |
| Minimum receipt value | Smallest purchase that can earn | Fraud prevention, cost control |
| Rounding mode | Whether earned points round up or down | Customer perception, cost |
**Confidence: Confirmed**

## Fraud & Abuse Limits
| Setting | What It Does | Affects |
|---|---|---|
| Maximum receipts per day | Caps daily receipt submissions per customer | Fraud prevention |
| Low-value receipt daily limit | Stricter cap on very small receipts | Prevents purchase-splitting abuse |
| Low-value threshold | The amount below which the stricter limit applies | Fraud prevention tuning |
| Maximum receipt age | How old a receipt can be and still earn | Fraud prevention |
| Receipt age before registration | Allowed age for receipts predating sign-up | Onboarding flexibility |
| Blacklisted businesses | Businesses whose receipts are blocked | Fraud prevention |
| Trusted-member override | Lifts the daily receipt limit for specific members | Flexibility for special cases |
**Confidence: Confirmed**

## Redemption Settings
| Setting | What It Does | Affects |
|---|---|---|
| Minimum points to redeem | Smallest balance needed to redeem | Reward pacing |
| Redemption step | Increments in which points are redeemed | Reward structure |
| Value per point | The monetary worth of a point | Reward economics |
| Rewards catalogue | The rewards and coupons on offer | Customer choice |
**Confidence: Confirmed**

## Tier & Expiry Settings
| Setting | What It Does | Affects |
|---|---|---|
| Tier thresholds | Activity needed to reach each tier | Recognition and retention |
| Automatic upgrade | Whether customers move up automatically | Customer experience |
| Automatic downgrade | Whether customers move down automatically | Fairness of rolling tiers |
| Expiry policy & duration | Whether and when points expire | Urgency, reward liability |
**Confidence: Confirmed**

## Bonus Settings
| Setting | What It Does | Affects |
|---|---|---|
| Welcome bonus | Points granted on joining | Enrolment appeal |
| Birthday bonus | Points granted on birthday | Loyalty and delight |
**Confidence: Inferred (presence confirmed; exact amounts configurable)**

## Communication Settings
| Setting | What It Does | Affects |
|---|---|---|
| SMS sending | Enables SMS campaigns and codes | Reach |
| Email sending | Enables email campaigns | Reach |
| Per-channel consent | Customer's agreed channels | Compliance, deliverability |
**Confidence: Confirmed**

## Configuration Levels
- **Per retailer/brand:** earning, limits, redemption, tiers, expiry, bonuses, rewards.
- **Per customer:** communication consent, trusted-member override.
- **Always enforced (not configurable):** receipt validation, single-use receipts, no double-spending, complete points history, consent history, audit of changes.
**Confidence: Confirmed**
