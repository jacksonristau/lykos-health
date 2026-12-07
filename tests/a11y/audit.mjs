import { chromium } from 'playwright';
import AxeBuilder from '@axe-core/playwright';

const B = process.argv[2] || 'http://127.0.0.1:5238';
const browser = await chromium.launch();
const context = await browser.newContext(); const page = await context.newPage();
const results = [];
const tags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'best-practice'];

async function audit(name) {
  const r = await new AxeBuilder({ page }).withTags(tags).analyze();
  results.push({ name, violations: r.violations.map(v => ({ id: v.id, impact: v.impact, nodes: v.nodes.length, help: v.help, target: v.nodes[0]?.target.join(' ') })) });
}
const focused = () => page.evaluate(() => { const a = document.activeElement; return a ? `${a.tagName.toLowerCase()}${a.id ? '#' + a.id : ''}${a.className ? '.' + String(a.className).split(' ')[0] : ''}` : null; });

// ---- Public ----
await page.goto(B + '/'); await audit('home');
await page.keyboard.press('Tab');
const firstTab = await focused();
await page.keyboard.press('Enter');
const afterSkip = await focused();

await page.goto(B + '/Report/Submit'); await audit('submit (empty)');
await page.click('button[type=submit]');
await page.waitForLoadState();
const errFocus = await focused(); await audit('submit (errors)');
// keyboard-only: activate first error link -> focus moves to field
await page.keyboard.press('Tab'); await page.keyboard.press('Enter');
const errLinkTarget = await focused();

// keyboard-only full submission
await page.goto(B + '/Report/Submit');
await page.focus('#category-0'); await page.keyboard.press('Space');
await page.keyboard.press('Tab'); await page.keyboard.type('Keyboard-only test: raw food left out at room temperature');
await page.keyboard.press('Tab'); await page.keyboard.type('77 Keyboard Lane');
await page.keyboard.press('Tab'); await page.fill('#Input_ObservedDate', new Date(Date.now() - 86400000).toISOString().slice(0, 10));
await page.keyboard.press('Tab'); await page.keyboard.press('Tab'); // email -> submit
const onSubmit = await focused();
await page.keyboard.press('Enter'); await page.waitForURL(/Confirmation/);
const trackingId = await page.textContent('.tracking-id strong');
await audit('confirmation');

await page.goto(B + '/Status'); await audit('status (empty)');
await page.goto(B + '/Status?id=nope'); await audit('status (invalid)');
await page.goto(B + '/Status?id=' + trackingId); await audit('status (found)');
await page.goto(B + '/StatusCode/404'); await audit('404');

// ---- Staff ----
await page.goto(B + '/Account/Login'); await audit('login');
await page.fill('#Input_Email', process.env.ADMIN_EMAIL || 'admin@local.test'); await page.fill('#Input_Password', 'wrong-password');
await page.click('button[type=submit]'); await page.waitForLoadState(); await audit('login (error)');
await page.fill('#Input_Password', process.env.ADMIN_SEED_PASSWORD || 'local-seed-password'); await page.click('button[type=submit]');
await page.waitForURL(/ChangePassword/); await audit('change password (required)');
await page.fill('#Input_CurrentPassword', process.env.ADMIN_SEED_PASSWORD || 'local-seed-password');
await page.fill('#Input_NewPassword', process.env.ADMIN_NEW_PASSWORD || 'local-admin-passphrase'); await page.fill('#Input_ConfirmPassword', process.env.ADMIN_NEW_PASSWORD || 'local-admin-passphrase');
await page.click('main button[type=submit]'); await page.waitForLoadState(); await audit('change password (done)');

await page.goto(B + '/Staff'); await audit('dashboard');
await page.goto(B + '/Staff?Status=New&Sort=Oldest'); await audit('dashboard (filtered)');
await page.goto(B + '/Staff?Category=Other'); await audit('dashboard (empty)');
await page.goto(B + '/Staff');
await page.click('table a'); await page.waitForURL(/Staff\/Report/); await audit('report detail');
await page.click('button[name=to]'); await page.waitForLoadState(); await audit('report detail (status changed)');
const statusFocus = await focused();
await page.fill('#NoteBody', 'Accessibility audit note'); await page.click('text=Add note'); await page.waitForLoadState(); await audit('report detail (note)');
await page.click('text=Add note'); await page.waitForLoadState(); await audit('report detail (note error)');

await page.goto(B + '/Admin/Staff'); await audit('admin staff');
await page.fill('#Input_Email', 'a11y-staff@local.test'); await page.click('text=Create account'); await page.waitForLoadState(); await audit('admin staff (created)');
await page.fill('#Input_Email', 'not-an-email'); await page.click('text=Create account'); await page.waitForLoadState(); await audit('admin staff (error)');

// Reflow / zoom: 320 CSS px wide (WCAG 1.4.10) - no horizontal page scroll
await page.setViewportSize({ width: 320, height: 800 });
const reflow = {};
for (const u of ['/', '/Report/Submit', '/Status?id=' + trackingId, '/Staff', '/Admin/Staff']) {
  await page.goto(B + u);
  reflow[u] = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1);
}

await browser.close();
const total = results.reduce((n, r) => n + r.violations.length, 0);
console.log(JSON.stringify({ pagesAudited: results.length, totalViolations: total,
  violations: results.filter(r => r.violations.length),
  keyboard: { firstTab, afterSkip, errFocus, errLinkTarget, onSubmit, trackingId, statusFocus }, reflow }, null, 1));
