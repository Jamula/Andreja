import { expect, test } from "@playwright/test";

test.beforeEach(async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "Sign in to Andreja" })).toBeVisible();
  await page.getByRole("button", { name: "Sign in to the development workspace" }).click();
  await expect(page.getByRole("heading", { name: "Capture what matters, then choose what changes." }))
    .toBeVisible();
  await expect(page.getByText("Loading tasks…")).toHaveCount(0);
});

test("supports keyboard navigation and a responsive task workspace", async ({ page }) => {
  const accountLink = page.getByRole("link", { name: "Account and security" });
  await accountLink.focus();
  await expect(accountLink).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(page.getByLabel("Title", { exact: true })).toBeFocused();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await expect(page.getByRole("main")).toHaveAttribute("aria-labelledby", "page-title");
});

test("requires review before saving an assistant proposal", async ({ page }) => {
  const title = `Playwright ${test.info().project.name} synthetic task`;
  await page.getByLabel("What do you need to do?").fill(title);
  await page.getByRole("button", { name: "Prepare proposal" }).click();
  await expect(page.getByRole("heading", { name: "Exact proposed change" })).toBeVisible();
  await expect(page.locator(".proposal")).toContainText(title);
  await expect(page.locator(".task-item").filter({ hasText: title })).toHaveCount(0);
  await page.getByRole("button", { name: "Confirm and save task" }).click();
  const task = page.locator(".task-item").filter({ hasText: title });
  await expect(task).toBeVisible();
  await task.getByRole("button", { name: "Mark complete" }).click();
  await expect(task).toContainText("Completed");
});
