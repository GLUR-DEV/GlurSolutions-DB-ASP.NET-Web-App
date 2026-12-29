// Starts one old version of the admin app for DevAssist's screenshots, with a database of its own and made-up content.
//
//   node start-admin.mjs <port> <empty data folder>      (run from the copied version's folder)
//
// Needs SQL Server LocalDB and sqlcmd. The app runs behind a small proxy, because its cookies only work over https:
// the proxy says that visits came over https, and signs in with a made-up account. Every connection string and key is
// set here, so the live database and storage can't be reached.
import { spawn, execFileSync } from 'node:child_process';
import { pbkdf2Sync, randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import { userInfo } from 'node:os';
import path from 'node:path';

const [port, data] = process.argv.slice(2);
// DevAssist hides the home folder, which LocalDB needs to start. Only this command gets the real one; the app connects
// to LocalDB by its pipe address and never sees the user-secrets in the home folder.
const home = userInfo().homedir;
const localDb = action => execFileSync('sqllocaldb', [action, 'MSSQLLocalDB'], {
  encoding: 'utf8', env: { ...process.env, USERPROFILE: home, LOCALAPPDATA: path.join(home, 'AppData', 'Local'), APPDATA: path.join(home, 'AppData', 'Roaming') }
});
localDb('start');
const SERVER = /np:\S+/.exec(localDb('info'))?.[0];
if (!SERVER) { console.error('error: LocalDB did not start'); process.exit(1); }
const PREFIX = 'GlurScreenshots_';
const db = PREFIX + port;

const sql = (database, text) => {
  const file = path.join(data, 'query.sql');
  writeFileSync(file, `SET NOCOUNT ON; SET QUOTED_IDENTIFIER ON;\n${text}`);
  execFileSync('sqlcmd', ['-S', SERVER, '-E', '-b', '-d', database, '-i', file], { stdio: 'inherit' });
};

// DevAssist stops this script without warning, so databases of earlier runs are removed here, once they are an hour old
sql('master', `DECLARE @s nvarchar(max) = N'';
SELECT @s += N'ALTER DATABASE ' + QUOTENAME(name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(name) + N';'
FROM sys.databases WHERE name LIKE '${PREFIX.replace('_', '[_]')}%' AND (create_date < DATEADD(hour, -1, GETDATE()) OR name = '${db}');
EXEC (@s);`);

const inner = await new Promise(done => { const s = net.createServer().listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => done(p)); }); });
const username = 'sample-admin';
const password = randomBytes(18).toString('hex');
const salt = randomBytes(16);
const app = spawn('dotnet', ['bin/Release/net10.0/GlurSolutions.Web.dll'], {
  stdio: 'inherit',
  env: {
    ...process.env,
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: `http://127.0.0.1:${inner}`,
    ConnectionStrings__DefaultConnection: `Server=${SERVER};Database=${db};Trusted_Connection=True;TrustServerCertificate=True`,
    Storage__ConnectionString: 'none',
    Storage__PicturesContainerSas: '',
    Snapshot__Key: 'none',
    Seed__Enabled: 'true',
    Admin__Username: username,
    Admin__PasswordHash: `v1.600000.${salt.toString('base64')}.${pbkdf2Sync(password, salt, 600000, 32, 'sha256').toString('base64')}`
  }
});
app.on('exit', code => process.exit(code || 1));

const call = (method, url, headers = {}, body) => new Promise((resolve, reject) => {
  const req = http.request({ host: '127.0.0.1', port: inner, method, path: url, headers: { 'x-forwarded-proto': 'https', ...headers } }, res => {
    let text = '';
    res.on('data', d => { text += d; }).on('end', () => resolve({ status: res.statusCode, text, cookies: (res.headers['set-cookie'] || []).map(c => c.split(';')[0]) }));
  });
  req.on('error', reject).end(body);
});
while (await call('GET', '/healthz').then(r => r.status !== 200, () => true)) await new Promise(r => setTimeout(r, 200));

// The seeded projects with believable names, and a highlights draft in versions that have that tab
const picture = 'https://glurstudiosstorage.blob.core.windows.net/images/GSProjectCard.png';
const names = ['Harbour Cafe Website', 'Garden Planner', 'Booking Calendar', 'Recipe Box', 'Fitness Log', 'Photo Archive'];
const highlight = (n, keep, title, area, pictures) => ({
  Keep: keep, IsCurrent: false, Area: area, Version: `1.${n}.0`, Title: title, Problem: 'Visitors on phones had to scroll sideways to read the menu.',
  Fix: 'The menu was rebuilt as a list that fits any screen.', Skills: 'HTML / CSS / JS', Why: 'A clear change that visitors notice.', Key: `sample${n}key`,
  ...(pictures ? { ImagePath: picture, ImageAlt: 'The new menu.', BeforeImagePath: picture, BeforeImageAlt: 'The old menu.', BeforeVersion: `1.${n - 1}.0` } : {})
});
const draft = JSON.stringify({
  Mode: 'fresh', FromVersion: '1.0.0', ToVersion: '1.4.0', PictureFiles: [],
  Highlights: [highlight(2, true, 'Menu is easy to read on phones', 'Design', true), highlight(3, true, 'Pages load twice as fast', 'Performance', false), highlight(4, false, 'Bookings are confirmed by email', 'Features', false)],
  Milestones: [{ Keep: true, Date: '2026-03-02', Version: '1.0.0', Text: 'The website went live.' }, { Keep: true, Date: '2026-05-18', Version: '1.4.0', Text: 'Customers could book a table online.' }],
  Suggestions: {}
}).replace(/'/g, "''");
sql(db, `
${names.map((name, i) => `UPDATE Projects SET Title = N'${name}' WHERE SortOrder = ${i + 1};`).join('\n')}
UPDATE Projects SET ShortDescription = N'A small project used as an example.', Summary = N'An example project, showing how the content of a page is edited.',
  CoverImagePath = N'${picture}', CoverAlt = Title + N' screenshot', Role = N'Designer and developer', Tools = N'C#, SQL', Timeframe = N'6 weeks';
UPDATE Slides SET Caption = REPLACE(REPLACE(Caption, N'[', N''), N']', N'');
UPDATE ProjectNotes SET Body = REPLACE(REPLACE(Body, N'[', N''), N']', N'');
IF OBJECT_ID('HighlightDrafts') IS NOT NULL
  EXEC (N'INSERT HighlightDrafts (ProjectId, SavedUtc, ContentJson) VALUES (1, GETUTCDATE(), N''${draft.replace(/'/g, "''")}'')');`);

// Sign in once; the proxy adds the session to every page except the sign-in page
const form = await call('GET', '/Admin/Login');
const token = /name="__RequestVerificationToken"[^>]*value="([^"]+)"/.exec(form.text)?.[1];
const signedIn = await call('POST', '/Admin/Login', { cookie: form.cookies.join('; '), 'content-type': 'application/x-www-form-urlencoded' },
  new URLSearchParams({ 'Input.Username': username, 'Input.Password': password, __RequestVerificationToken: token || '' }).toString());
const session = signedIn.cookies.find(c => c.startsWith('__Host-glur-admin='));
if (!session) { console.error(`error: signing in failed (HTTP ${signedIn.status})`); app.kill(); process.exit(1); }

http.createServer((req, res) => {
  const isLogin = /^\/admin\/login/i.test(req.url);
  const cookies = (req.headers.cookie || '').split('; ').filter(c => c && !c.startsWith('__Host-glur-admin='));
  const headers = { ...req.headers, 'x-forwarded-proto': 'https', cookie: [...cookies, ...(isLogin ? [] : [session])].join('; ') };
  if (headers.origin) headers.origin = headers.origin.replace('http:', 'https:');
  const out = http.request({ host: '127.0.0.1', port: inner, method: req.method, path: req.url, headers }, reply => {
    if (reply.headers.location) reply.headers.location = reply.headers.location.replace(/^https:\/\/127\.0\.0\.1:\d+/, '');
    res.writeHead(reply.statusCode, reply.headers);
    reply.pipe(res);
  });
  out.on('error', () => { res.writeHead(502); res.end(); });
  req.pipe(out);
}).listen(Number(port), '127.0.0.1');
