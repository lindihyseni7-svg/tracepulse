import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { createServer, type Server } from "node:http";
import type { AddressInfo } from "node:net";

/** A shop that the test can switch off, and that also takes the alerts. */
let shop: Server;
let works = true;
const alerts: string[] = [];
let address = "";
test.beforeAll(async () => {
  shop = createServer((request, response) => {
    if (request.url === "/alerts") { let body = ""; request.on("data", (part) => { body += part; }).on("end", () => { alerts.push(JSON.parse(body).event); response.end(); }); return; }
    response.writeHead(works ? 200 : 503).end("ok");
  });
  await new Promise<void>((resolve) => shop.listen(0, "127.0.0.1", resolve));
  address = `http://127.0.0.1:${(shop.address() as AddressInfo).port}`;
});
test.afterAll(() => { shop.closeAllConnections(); shop.close(); });

async function look(page: Page, name: string) {
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  const { violations } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  expect(violations.map(({ id, nodes }) => `${name}: ${id} ${nodes[0]?.html}`)).toEqual([]);
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth), `${name} is too wide`).toBeLessThanOrEqual(0);
  if (process.env.SCREENSHOTS) await page.screenshot({ path: `${process.env.SCREENSHOTS}/${name}.png`, fullPage: true });
}

test("somebody adds a monitor, it goes down, sends an alert and recovers", async ({ page, browser }) => {
  test.setTimeout(150_000);
  const stamp = Date.now();
  await page.goto("/register");
  await look(page, "register");
  await page.getByLabel("Your name").fill("Ana Krasniqi");
  await page.getByLabel("Email").fill(`ana.${stamp}@example.com`);
  await page.getByLabel("Password").fill("a-long-password");
  await page.getByRole("button", { name: "Create account" }).click();
  await expect(page.getByRole("heading", { name: "Nothing is checked yet" })).toBeVisible();

  await page.getByRole("link", { name: "Settings" }).click();
  await page.getByLabel("Webhook").fill(`${address}/alerts`);
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Saved.")).toBeVisible();
  await page.getByRole("button", { name: "Send a test" }).click();
  await expect(page.getByText("The test has arrived.")).toBeVisible();
  expect(alerts).toEqual(["monitor.down"]);
  await look(page, "settings");

  await page.getByRole("link", { name: "Monitors", exact: true }).click();
  await page.getByRole("button", { name: "New monitor" }).click();
  const form = page.getByRole("dialog", { name: "New monitor" });
  await form.getByLabel("Name").fill("Shop");
  await form.getByLabel("Address").fill("ftp://example.com");
  await form.getByLabel("How often").selectOption("Every minute");
  await form.getByRole("button", { name: "Start checking" }).click();
  await expect(form.getByText("Enter a public address")).toBeVisible();
  await form.getByLabel("Address").fill(address);
  await form.getByText("What counts as working").click();
  await form.getByLabel("Text in the answer (optional)").fill("ok");
  await look(page, "monitor-form");
  await form.getByRole("button", { name: "Start checking" }).click();
  await expect(page.getByRole("heading", { name: "Shop", level: 1 })).toBeVisible();
  await expect(page.getByText("Status 200").first()).toBeVisible({ timeout: 25_000 });

  await page.getByRole("link", { name: "Status pages" }).click();
  await page.getByRole("button", { name: "New status page" }).click();
  await page.getByLabel("Title").fill(`Shop ${stamp}`);
  await page.getByRole("button", { name: "Publish" }).click();
  await expect(page.getByRole("heading", { name: `Shop ${stamp}` })).toBeVisible();

  works = false;
  await page.getByRole("link", { name: "Monitors", exact: true }).click();
  await page.getByRole("link", { name: "Shop" }).click();
  await page.waitForTimeout(10_500);
  await page.getByRole("button", { name: "Check now" }).click();
  await expect(page.getByText("Answered with status 503").first()).toBeVisible();
  // The second look comes by itself after 30 seconds.
  await expect(page.getByText("Shop is down")).toBeVisible({ timeout: 60_000 });
  await expect.poll(() => alerts.length, { timeout: 15_000 }).toBe(2);

  const visitor = await browser.newPage();
  await visitor.goto(`/status/shop-${stamp}`);
  await expect(visitor.getByText("Nothing works at the moment")).toBeVisible();
  await expect(visitor.getByText(address)).toHaveCount(0);

  works = true;
  await page.waitForTimeout(8_000);
  await page.getByRole("button", { name: "Check now" }).click();
  await expect(page.getByText("Shop was down")).toBeVisible({ timeout: 15_000 });
  await expect.poll(() => alerts.at(-1), { timeout: 15_000 }).toBe("monitor.recovered");
  await expect(visitor.getByText("Everything works")).toBeVisible({ timeout: 15_000 });

  await page.getByRole("button", { name: "Delete" }).click();
  await page.getByRole("button", { name: "Delete monitor" }).click();
  await expect(page.getByRole("heading", { name: "Nothing is checked yet" })).toBeVisible();
});

test("a visitor tries the demo", async ({ page }) => {
  await page.goto("/");
  await look(page, "start");
  await page.getByRole("button", { name: "Try the demo" }).first().click();
  await expect(page.getByRole("heading", { name: "Monitors", level: 1 })).toBeVisible();
  await expect(page.getByText("This is a demo.")).toBeVisible();
  await look(page, "monitors");
  await page.getByRole("link", { name: "GitHub status API" }).click();
  await expect(page.getByRole("slider", { name: "Response time" })).toBeVisible();
  await page.getByRole("button", { name: "Week" }).click();
  await page.getByRole("slider", { name: "Response time" }).focus();
  await page.keyboard.press("ArrowLeft");
  await look(page, "monitor");
  await page.getByText("Show as a table").click();
  await expect(page.getByRole("table")).toBeVisible();
  await page.getByRole("link", { name: "Incidents" }).click();
  await expect(page.getByRole("heading", { name: "Open now" })).toBeVisible();
  await look(page, "incidents");
  await page.getByRole("link", { name: "Status pages" }).click();
  await look(page, "status-pages");
  await page.goto((await page.getByRole("link", { name: "Open" }).getAttribute("href"))!);
  await expect(page.getByText("This is an example.")).toBeVisible();
  await look(page, "public-status");
});

test("everything fits on a phone, also in the dark", async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 375, height: 800 }, colorScheme: "dark", reducedMotion: "reduce" });
  const page = await context.newPage();
  await page.goto("/");
  await look(page, "phone-start");
  await page.getByRole("button", { name: "Try the demo" }).first().click();
  await expect(page.getByRole("link", { name: "Checkout page" })).toBeVisible();
  await look(page, "phone-monitors");
  await page.getByRole("link", { name: "Checkout page" }).click();
  await expect(page.getByRole("slider", { name: "Response time" })).toBeVisible();
  await look(page, "phone-monitor");
  await page.goto("/nothing-here");
  await expect(page.getByRole("heading", { name: "This page does not exist" })).toBeVisible();
});

test("nobody sees the app without signing in", async ({ page }) => {
  await page.goto("/monitors");
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();
  await page.getByLabel("Email").fill("nobody@example.com");
  await page.getByLabel("Password").fill("wrong-password");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByRole("alert")).toHaveText("The email address or the password is wrong.");
});
