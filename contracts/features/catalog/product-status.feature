@service:catalog @operation:setMyProductStatus @UC-006
Feature: Deactivate and reactivate a product
  A seller takes a product off sale and puts it back; nothing is deleted (FR-CAT-008). Reactivating is publishing, so the
  shop needs a pickup address and payout details (FR-CAT-009, FR-SHOP-011).

  Background:
    Given a loaded category tree
    And a seller whose shop has a pickup address and payout details
    And the seller has a product "Áo thun cotton"

  @FR-CAT-008
  Scenario: Deactivating a product (2a)
    When the seller sets the product status to "inactive"
    Then the response status is 200
    And the status result is "inactive" at version 2
    And the stored product status is "inactive"
    And the inventory received no change

  @FR-CAT-009 @FR-SHOP-011
  Scenario: Reactivating with a ready shop (2b)
    Given the product is inactive
    When the seller sets the product status to "active"
    Then the response status is 200
    And the status result is "active" at version 3
    And the stored product status is "active"

  @FR-CAT-009 @FR-SHOP-011
  Scenario: Reactivating is refused while the shop lacks payout details (2b)
    Given the product is inactive
    And the seller's shop no longer has payout details
    When the seller sets the product status to "active"
    Then the response status is 409
    And the error code is "catalog.shop_not_ready"
    And the details are exactly "catalog.shop_payout_missing" at "shop.payout"
    And the stored product status is "inactive"

  @FR-CAT-008
  Scenario: Setting the current status again changes nothing
    When the seller sets the product status to "active"
    Then the response status is 200
    And the status result is "active" at version 1
    And the stored product is unchanged

  @FR-CAT-008
  Scenario: An unknown status is refused
    When the seller sets the product status to "deleted"
    Then the response status is 400
    And the details include "catalog.status_invalid" at "status"

  @FR-ROLE-004
  Scenario: Another seller cannot change the status (1a)
    Given the caller is now another seller with a ready shop
    When the seller sets the product status to "inactive"
    Then the response status is 404
    And the stored product is unchanged

  @FR-ROLE-003
  Scenario: A user without the Seller role cannot change the status
    Given the caller is now a signed-in user without the Seller role
    When the seller sets the product status to "inactive"
    Then the response status is 403
    And the stored product is unchanged
