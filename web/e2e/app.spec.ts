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
  await page.getByLabel("Your name").fill("Ana Krasniqi");
  await page.getByLabel("Email").fill(`ana.${stamp}@example.com`);
  await page.getByLabel("Password").fill("a-long-password");
  await page.getByRole("button", { name: "Create account" }).click();
  await expect(page.getByRole("heading", { name: "Overview" })).toBeVisible();

  await page.getByRole("link", { name: "Settings" }).click();
  await page.getByLabel("Webhook").fill(`${address}/alerts`);
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Saved.")).toBeVisible();
  await page.getByRole("button", { name: "Send a test" }).click();
  await expect(page.getByText("The test has arrived.")).toBeVisible();
  expect(alerts).toEqual(["monitor.down"]);

  await page.getByRole("navigation", { name: "Main" }).getByRole("link", { name: "Monitors", exact: true }).click();
  await page.getByRole("button", { name: "New monitor" }).click();
  const form = page.getByRole("dialog", { name: "New monitor" });
  await form.getByRole("textbox", { name: "Name" }).fill("Shop");
  await form.getByRole("textbox", { name: "Address" }).fill("ftp://example.com");
  await form.getByLabel("How often").selectOption("Every minute");
  await form.getByRole("button", { name: "Start checking" }).click();
  await expect(form.getByText("Enter a public address")).toBeVisible();
  await form.getByRole("textbox", { name: "Address" }).fill(address);
  await form.getByText("What counts as working").click();
  await form.getByLabel("Text in the answer (optional)").fill("ok");
  await look(page, "monitor-form");
  await form.getByRole("button", { name: "Start checking" }).click();
  await expect(page.getByRole("heading", { name: "Shop", level: 1 })).toBeVisible();
  await expect(page.getByText("Status 200").first()).toBeVisible({ timeout: 25_000 });

  await page.getByRole("navigation", { name: "Main" }).getByRole("link", { name: "Status pages" }).click();
  await page.getByRole("button", { name: "New status page" }).click();
  await page.getByLabel("Title").fill(`Shop ${stamp}`);
  await page.getByRole("button", { name: "Publish" }).click();
  await expect(page.getByRole("heading", { name: `Shop ${stamp}` })).toBeVisible();

  works = false;
  await page.getByRole("navigation", { name: "Main" }).getByRole("link", { name: "Monitors", exact: true }).click();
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

/** Every page of the demo, with the same questions to each: can everybody read it, does it fit, does it run without errors? */
async function walk(page: Page) {
  const problems: string[] = [];
  page.on("pageerror", (error) => problems.push(error.message));
  await page.goto("/");
  await look(page, "start");
  await page.getByRole("button", { name: "Open the demo" }).first().click();
  await expect(page.getByRole("heading", { name: "Overview", level: 1 })).toBeVisible();
  const read = async (path: string) => (await page.request.get(`/api${path}`)).json();
  const [incidents, monitors, tests, pages] = await Promise.all(["/incidents", "/monitors", "/collections", "/status-pages"].map(read));
  const incident = incidents.find((item: { monitorId: string | null; resolvedAt: string | null }) => !item.monitorId && !item.resolvedAt).id;
  const trace = (await read(`/incidents/${incident}`)).suspects[0].traceId;
  const paths = {
    overview: "/overview", services: "/services", service: "/services/payments", traces: "/traces", trace: `/traces/${trace}`, logs: "/logs", incidents: "/incidents", incident: `/incidents/${incident}`,
    goals: "/goals", monitors: "/monitors", monitor: `/monitors/${monitors[0].id}`, tests: "/tests", test: `/tests/${tests[0].id}`, edit: `/tests/${tests[0].id}/edit`, maintenance: "/maintenance",
    connect: "/connect", team: "/team", settings: "/settings", "status-pages": "/status-pages", "public-status": `/status/${pages[0].slug}`, photos: "/photos", "not-found": "/nothing-here",
  };
  for (const [name, path] of Object.entries(paths)) {
    await page.goto(path);
    await expect(page.getByText("Loading", { exact: true })).toHaveCount(0);
    await look(page, name);
  }
  expect(problems).toEqual([]);
}

test("every page is easy to use on a computer", async ({ page }) => { test.setTimeout(150_000); await walk(page); });

test("every page fits on a phone, also in the dark", async ({ browser }) => {
  test.setTimeout(150_000);
  const context = await browser.newContext({ viewport: { width: 375, height: 800 }, colorScheme: "dark", reducedMotion: "reduce" });
  await walk(await context.newPage());
});

test("from an incident to the service that caused it", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Open the demo" }).first().click();
  const menu = page.getByRole("navigation", { name: "Main" });
  await menu.getByRole("link", { name: "Incidents" }).click();
  await page.getByRole("link", { name: /payments/ }).first().click();
  await expect(page.getByRole("heading", { name: "It begins in payments" })).toBeVisible();
  await page.getByRole("button", { name: "I take care of it" }).click();
  await expect(page.getByText("Taken by Demo")).toBeVisible();
  await page.getByRole("link", { name: "Open this request" }).click();
  await expect(page.getByText("The error begins in payments")).toBeVisible();

  await menu.getByRole("link", { name: "Overview" }).click();
  await page.getByRole("button", { name: "Send good requests" }).click();
  await expect(page.getByText("The incident closes")).toBeVisible();
  await page.goto("/incidents");
  await page.getByRole("link", { name: /payments/ }).first().click();
  await expect(page.getByRole("heading", { name: "payments was broken" })).toBeVisible();

  await page.keyboard.press("Control+k");
  await page.keyboard.type("catalog");
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(/services\/catalog/);
});

test("requests come out of an OpenAPI description and run", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Open the demo" }).first().click();
  await expect(page.getByRole("heading", { name: "Overview", level: 1 })).toBeVisible();
  await page.goto("/tests");
  await page.getByRole("button", { name: "From OpenAPI" }).click();
  await page.getByLabel("Address of the description").fill(new URL("/openapi/v1.json", page.url()).href);
  await page.getByRole("button", { name: "Read it" }).click();
  await expect(page.getByText(/40 requests/)).toBeVisible();
  await page.getByRole("button", { name: "Close" }).click();
  await page.getByRole("link", { name: "TracePulse API" }).click();
  await page.getByRole("button", { name: "Run" }).click();
  await expect(page.getByText("All 4 worked").first()).toBeVisible({ timeout: 15_000 });
});

test("an owner invites somebody who can only look", async ({ page, browser }) => {
  const stamp = Date.now();
  const signUp = async (person: Page, name: string) => {
    await person.getByLabel("Your name").fill(name);
    await person.getByLabel("Email").fill(`${name.toLowerCase()}.${stamp}@example.com`);
    await person.getByLabel("Password").fill("a-long-password");
    await person.getByRole("button", { name: "Create account" }).click();
    await expect(person.getByRole("heading", { name: "Overview", level: 1 })).toBeVisible();
  };
  await page.goto("/register");
  await signUp(page, "Owner");
  await page.goto("/team");
  await page.getByRole("button", { name: "Invite" }).click();
  await page.getByRole("dialog").getByText("Viewer").click();
  await page.getByRole("dialog").getByRole("button", { name: "Make a link" }).click();
  const link = (await page.getByRole("dialog").getByText("#").textContent())!;
  const viewer = await (await browser.newContext()).newPage();
  await viewer.goto(link);
  await expect(viewer.getByRole("heading", { name: /^Join / })).toBeVisible();
  await signUp(viewer, "Viewer");
  await expect(viewer.getByText("You can look at everything here.")).toBeVisible();
  await viewer.goto("/monitors");
  await expect(viewer.getByRole("heading", { name: "Monitors", level: 1 })).toBeVisible();
  await expect(viewer.getByRole("button", { name: "New monitor" })).toHaveCount(0);
});

test("nobody sees the app without signing in", async ({ page }) => {
  await page.goto("/monitors");
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();
  await look(page, "sign-in");
  await page.getByLabel("Email").fill("nobody@example.com");
  await page.getByLabel("Password").fill("wrong-password");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByRole("alert")).toHaveText("The email address or the password is wrong.");
  await page.goto("/register");
  await look(page, "register");
});
