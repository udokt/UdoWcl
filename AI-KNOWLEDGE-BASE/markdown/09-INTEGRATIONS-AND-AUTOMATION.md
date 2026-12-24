# UdoWcl — Integrations & Automation (Marketing)

> RAG note: The external services UdoWcl works with and the automatic processes that run behind the scenes, in plain language.

## External Services

### Official Receipt Data
UdoWcl checks scanned receipts against official receipt data so that only genuine purchases earn points. This is the foundation of the programme's fraud resistance.
**Benefit:** Trustworthy rewards based on real transactions.
**Confidence: Confirmed**

### SMS
UdoWcl sends text messages for one-time sign-in codes and for marketing campaigns.
**Benefit:** Reliable, direct reach to customers' phones.
**Confidence: Confirmed**

### Email
UdoWcl sends email for marketing campaigns and notifications.
**Benefit:** A cost-effective channel for richer messages.
**Confidence: Confirmed**

### Legacy Programme Migration
UdoWcl can import members and history from a previous loyalty system, so retailers switching to UdoWcl keep their existing customers and balances.
**Benefit:** Smooth switch-over with no loss of customer value.
**Confidence: Confirmed**

## Automatic Background Processes

### Birthday Bonuses
Runs daily to credit birthday points to customers whose birthday it is.
**Benefit:** Automated delight, no manual work.
**Confidence: Confirmed**

### Points Expiry
Runs daily to expire points according to the retailer's policy.
**Benefit:** Encourages redemption and controls reward liability.
**Confidence: Confirmed**

### Account Deletion Clean-Up
Runs to complete account-deletion requests with proper data handling.
**Benefit:** Keeps the retailer compliant with privacy rules.
**Confidence: Confirmed**

### Receipt Retry
Automatically retries receipts that could not be confirmed the first time, up to a configurable number of attempts.
**Benefit:** Customers still get their points even after a temporary hiccup.
**Confidence: Confirmed**

### Campaign Sending & Results
Sends scheduled campaigns and, after a measurement window, calculates the added sales they produced.
**Benefit:** Hands-off campaign delivery with proven results.
**Confidence: Confirmed**

### Delivery Reports
Collects delivery outcomes for sent messages.
**Benefit:** Visibility into whether messages reached customers.
**Confidence: Confirmed**

### Special Offer Coupon Expiry
Automatically expires unused offer coupons at the end of an offer.
**Benefit:** Clean, time-limited promotions without manual clean-up.
**Confidence: Confirmed**

## What Happens If An External Service Is Temporarily Unavailable
UdoWcl is designed to be resilient. Receipts that cannot be confirmed immediately are retried automatically, so a temporary outage does not cost the customer their points. Messages and campaigns are handled by background processes that can catch up once services recover.
**Confidence: Inferred**
