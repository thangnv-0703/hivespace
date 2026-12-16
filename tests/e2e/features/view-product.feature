@UC-009 @FR-CAT-012 @FR-CAT-013 @FR-CAT-014 @FR-CAT-015 @FR-SHOP-009 @FR-SHOP-012 @FR-SHOP-014 @FR-SHOP-015 @UC-030
Feature: View a product
  FEAT-015 through the real stack: a seller publishes a product, opens its storefront page from the product list,
  a visitor reads it and chooses variants, and a deactivated product is no longer available. FEAT-011 adds the way to the
  shop: "View my shop" from the seller centre, the shop card on the product page, and the shop page's list following the product.

  Background:
    Given the storefront is shown in English

  @slow
  Scenario: A seller opens a published product on the storefront, and it disappears once deactivated
    When a visitor registers as "E2E User" with a new email address
    Then a verification email arrives with subject "Verify your HiveSpace email"
    When the visitor opens the verification link
    Then the page says "Email verified"
    And the visitor signs in from the home page
    Then the account menu shows the display name
    When the user follows the "Seller centre" link in the header
    And the user registers a shop with a unique name as "Individual"
    Then the dashboard shows the new shop and the checklist "0 of 2 done"
    When the user opens "Add address" from the dashboard checklist
    And the user saves the pickup address
    Then the pickup address badge says "Saved"
    And after a reload the pickup address still has the province "Hanoi"
    When the user saves the payout with account number "0071 0012 34567"
    Then the payout shows the masked number "•••• 4567" and not the digits
    When the user chooses "View my shop" on the dashboard
    Then the storefront shows the shop page of the new shop with its province and no products yet
    When the seller publishes a product with a red variant in stock and a blue variant sold out
    And the seller chooses "View on storefront" for the product
    Then the storefront shows the product's details, shop and return window
    And the price range is shown and a choice is asked for
    When the visitor chooses the colour "Red"
    Then the price is "₫150,000" and the availability is "Only 3 left"
    When the visitor chooses the colour "Blue"
    Then the price is "₫180,000" and the availability is "Sold out"
    When the visitor opens the shop from the product page
    Then the shop page lists the seller's product
    When the seller deactivates the product
    And a visitor who is not signed in opens the product's page
    Then the page says the product is not available and links home
    And within 60 seconds the shop page shows 0 products
