@UC-007 @FR-SRCH-001 @FR-SRCH-005 @FR-SRCH-009 @FR-SRCH-012 @FR-CAT-018 @FR-CAT-021
Feature: Browse and search by keyword
  FEAT-018 through the real stack: a seller lists products, a visitor finds them from the home page, by category and by
  keyword, and the seller's later changes show up in search within a minute. The run makes its own products, so it works
  on an empty database.

  Background:
    Given the storefront is shown in English

  @slow
  Scenario: A visitor browses and searches a seller's products, and sees the seller's changes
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
    When the user saves the payout with account number "0071 0012 34567"
    Then the payout shows the masked number "•••• 4567" and not the digits
    When the seller lists 22 jackets priced from 100,000 to 310,000 VND

    # Main flow, from the home page (alternate 1b)
    And a visitor who is not signed in opens the home page
    Then the home page shows the banner, every top-level category and the newest products
    And the category strip shows only what fits on one line
    When the visitor loads more products
    Then the next newest products are added

    When the visitor opens the "Toys - Mother & Baby" category tile
    Then the breadcrumb reads "Home, Toys - Mother & Baby"
    And the results include the jackets
    When the visitor opens the sub-category "Pregnancy Preparation"
    Then the breadcrumb reads "Home, Toys - Mother & Baby, Pregnancy Preparation"
    And there is no sub-category list and no filter panel
    When the visitor presses "Toys - Mother & Baby" in the breadcrumb
    Then the breadcrumb reads "Home, Toys - Mother & Baby"

    When the visitor opens the "Home & Living" category from the home page
    Then a deeper category can be reached from the sub-category list

    # Keyword, with and without diacritics (alternate 1a)
    When the visitor searches for the jackets without diacritics
    Then 20 of the 22 jackets are shown
    When the visitor loads more products
    Then all 22 jackets are shown
    When the visitor searches for the jackets with diacritics
    Then 20 of the 22 jackets are shown

    When the visitor filters the price from 100000 to 140000
    And the visitor sorts by "Price: high to low"
    Then 5 jackets are listed, the first priced "₫140,000"
    When the visitor opens the first product and comes back
    Then 5 jackets are listed, the first priced "₫140,000"
    When the visitor reloads the page
    Then 5 jackets are listed, the first priced "₫140,000"

    # No results (exception 2a)
    When the visitor searches for something no shop sells
    Then the page says no products match and how to broaden the search

    # The seller's changes (FR-CAT-018)
    Then a new product, its new name, its deactivation and its reactivation each reach search within 60 seconds
