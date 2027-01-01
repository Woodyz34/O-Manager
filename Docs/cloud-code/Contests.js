// Cloud Code script "Contests" for O-Manager (see Assets/Scripts/Contests/ContestCloud.cs).
//
// The weekly and daily contests: single player, one try each, a shared leaderboard and prize money when the
// contest is over. Eight contests run every week (Monday 00:00 to Sunday 23:59, Swedish time):
//   rc-forest    route choice game on an AI course on a forest map
//   rc-sprint    route choice game on an AI course on a sprint map
//   race-forest  a normal race, physics/speed 100 and a technique drawn for the contest (0-100)
//   race-sprint  a normal race, every value 100
//   run-forest   run it yourself in 3D on a forest map
//   run-sprint   run it yourself in 3D on a sprint map (a town)
//   guess-forest "Where did you start?" on forest maps, guess-sprint on sprint maps (2026-12-29, the user): five rounds,
//                each on its own map, standing still (Hard); the most points wins
// and four every day (2026-11-20, the user), each on a sprint or a forest map, half and half, drawn from the id:
//   rc           route choice game
//   race         a normal race (forest: middle or long, half and half, like every forest contest)
//   run          run it yourself in 3D
//   guess        "Where did you start?"
// "sprint" in the status tells the game which it is.
//
// The course of a guess contest is the list of its maps ("guess": [map ids]) in a stand-in course. The places are found by
// the first player who gets to each round ("guessSpot"; the first one stays, "spots" on the board), so everyone starts at
// the same ones and nobody can see them beforehand. A game older than 2.8.0 is not told about these contests.
//
// Everything is kept where players can not write it themselves, so nobody can run twice, peek at the results
// before running or give themselves prize money:
//   Private custom data "contest_<id>"          key "board": { course, entries: { <playerId>: entry } }
//   Private custom data "contest_<id>_r"        key "<playerId>": the replay of that player (route, route choices)
//   Protected player data of each player        key "contests": { list: [ { id, paid } ] }
// <id> is the period and the kind, e.g. "w2026-47_rc-forest" or "d2026-11-19_race-sprint".
//   Private custom data "contests_meta"         key "cleaned": { ids: [ contests already cleaned up ] }
//
// Clean-up: the replays (the GPS routes) and the course of a contest that is over are kept REPLAY_DAYS, so the
// players can look at the leaderboard and everyone's routes afterwards (2026-11-24, the user): a daily contest 7
// days, a weekly one 30 days. Then the next "status" call deletes them. The small list of names and results stays
// KEEP_DAYS (30) days after the end, so players who come back later still get their prize money; then it is
// deleted too.
//
// The first player of a contest lays its AI course in the game and sends it with "start"; everyone after runs
// the same course. The course (and so the map) is only ever sent to a player who has used their try, or when the
// contest is over: before that "status" tells only how long it is and how many controls it has. Prizes are worked out when a player asks for them after the contest is over ("claim").
//
// Set up once: Unity Cloud dashboard > Cloud Code > Scripts > Create script, name "Contests", type API, paste this
// file and publish. The web page does not read the parameters below from the script: add them by hand
// under Script parameters, with the same names and types.
//
// Parameters: action (String, required) and payload (String, JSON, optional).
// Actions:
//   status                       the current contests, my entry in each, entries so far; the course's length and
//                                controls when laid, the course itself only when I have started it
//   (status and recent: payload { guess: true } from a game that knows "Where did you start?")
//   guessSpot  { id, round, e, n, yaw }   the place of a round (1-5) in a guess contest I have started: mine if nobody has
//                                been there yet, else the one that is kept
//   guessSubmit { level, name, score, terrain, limit, rounds }   my result in the game's own mode, alone: kept when it is my
//                                best on that level; answers with my place
//   guessBoard { level, from }   everyone's best on that list ("easy-forest": a level and a kind of map; "easy" for games before
//                                2026-12-31), a page from row "from" (0 = the best);
//                                without "from" (games before 2026-12-29) the first 200 and my own
//   guessResult { level, player }   all five guesses of that player's best
//   start      { id, name, maps, course? }   use my one try: answers with the course to run. "course" lays it when
//                                nobody has yet (else the first one stays); "maps" lists the maps this game has,
//                                and a course on a map not in it is refused without using the try
//   submit     { id, score, seconds, replay }   my result (after start, once)
//   dnf        { id, replay }    did not finish (a missed control, or left on the way; 2026-12-03): only the way I
//                                ran, for the replays; no result, so I stay "Did not finish" (after start, once)
//   board      { id }            the leaderboard: only after my own run, or when the contest is over
//   replays    { id, players }   replays of up to 10 players (comma separated ids), same rule as board
//   claim                        the prizes (money and packs) of contests that are over and not paid yet (paid once)
//   recent                       the contests that ended lately and still have their leaderboard and GPS routes
//                                (daily 7 days, weekly 30 days): winner, number of runners and my place
//   ranking                      the world ranking (2026-11-24): the best players of the last 30 days, overall and
//                                per game and map type, see "World ranking" below; brings it up to date first
//   rankHistory { player }       one player's ranking day by day, for the line chart, and their wins of all time
//   relaySubmit { id, name, seconds }   the Monday Relay (2026-11-29): my team's time when it finished the last leg.
//                                id "m2026-11-30_relay-forest" or "..._relay-sprint"; from 21:00 that Monday (Swedish
//                                time) until 3 hours after the day ends; once per player. Counts in the world ranking.
//   online                       (2026-12-16) I am playing: my heartbeat; answers how many players have sent one in
//                                the last ONLINE_MS (the main menu shows "5 players online"). Kept in private custom
//                                data "online", key "players": { <playerId>: last heartbeat ms }
//   (status and start: payload { version: "2.9.0" }, the game's own version, 2027-01-01)
//   relayStatus { id }           how many teams of that Monday Relay have finished, and when the last one did (the
//                                main menu shows "Completed" when it is over)
//
// The world ranking is kept in (packed since 2026-12-31, see "Smaller in the cloud"):
//   Private custom data "contests_rank"         key "window": the contests of the last RANK_DAYS days with every
//                                                player's points; key "lists": the ranking lists as last worked out;
//                                                key "wins": every player's weekly/daily wins of all time
//   Private custom data "contests_rank_hist_<n>" key "h": the ranking history of the players whose id hashes to n
//                                                (RANK_HIST_SHARDS parts), one entry per day, kept for years

const { DataApi } = require("@unity-services/cloud-save-1.4");
const axios = require("axios-0.21");

const KINDS = {
  w: ["rc-forest", "rc-sprint", "race-forest", "race-sprint", "run-forest", "run-sprint", "guess-forest", "guess-sprint"],
  d: ["rc", "race", "run", "guess"],
  m: ["relay-forest", "relay-sprint"]    // the Monday Relay (a lobby race, MondayRelay.cs in the game): only for the ranking
};
// Kinds that are no longer run, still known so their prizes are paid and their data cleaned up
const OLD_KINDS = ["rc-forest", "rc-sprint", "race-forest", "race-sprint"];

function kindsOf(span) { return span === "w" ? KINDS.w : span === "m" ? KINDS.m : KINDS.d.concat(OLD_KINDS); }

// A sprint map or a forest map: in the kind, or for the daily contests drawn from the id
function isSprint(id) {
  const kind = id.substring(id.indexOf("_") + 1);
  if (/-sprint$/.test(kind)) return true;
  if (/-forest$/.test(kind)) return false;
  return ((seedOf(id + "#sprint") >>> 13) & 1) === 0;   // a high bit: the lowest bit of this hash hardly varies
}
const MAX_COURSE_CHARS = 120000;
const MAX_REPLAY_CHARS = 400000;
const MAX_NAME = 24;
const RUNNING_MINUTES = 180;       // a started run without a result is shown as "Did not finish" to the others after this
const LATE_MINUTES = 180;          // a run started before the end may be handed in up to 3 hours after it
const HISTORY_KEEP = 120;
const CLEAN_DAYS = 45;             // how far back clean-up looks (in case nobody opened the game for a while)
const KEEP_DAYS = 30;              // the leaderboard (names and results) is kept this long for late prize claims
// How long the replays (GPS routes) and the course are kept after the end (2026-11-24, the user: "radera dem en
// vecka efter eller en månad efter"): daily contests 7 days, weekly 30 days
const REPLAY_DAYS = { d: 7, w: 30, m: 30 };
const MAX_REPLAY_PLAYERS = 10;

function replaysUntil(id) { return endOf(id) + REPLAY_DAYS[id[0]] * 86400000; }
const CLEANED_KEEP = 400;

// Prizes (2026-11-19, the user): runner packs for the best, money for everyone who finishes.
// 2026-11-26 (the user): 4th of 15 got only 150 kr and 7th-15th all the same 100 kr. Now:
//   - places 1-3 all get packs (in a daily contest a Silver pack each), and 1st much more money than 2nd and 3rd
//   - everyone else goes smoothly from "tookPart" for the last place up to "fourth" % of what 3rd gets
//   - everyone gets more with every player who finishes; kept small so the packs do not flood the game
//   top        base money (kr) for places 1-3, on top of their packs
//   topGrowth  kr more for places 1-3 for every player who finishes
//   tookPart   base money for the last place
//   everyone   kr more for every place (also 1-3) for every player who finishes
//   fourth     4th gets this % of 3rd's money; places between 4th and last are spread evenly
//   packs      runner packs for places 1-3: "weekly" (Golden pack), "daily" (Silver pack), "normal" (the shop's
//              Bronze pack). The odds are in the game (PrizePacks.cs). A tie shares the place and its prize.
//   next, growth, share: only for older game versions that still show the prizes the old way
// Daily with 15 players: 1st Silver pack + 1 010 kr, 2nd Silver + 540, 3rd Silver + 380, 4th 305 ... 15th 160 kr.
// Weekly with 15 players: 1st Golden + 1 670 kr, 2nd Silver + Bronze + 995, 3rd Silver + 695, 4th 555 ... 15th 320 kr.
const PRIZES = {
  w: { top: [800, 500, 350], topGrowth: [50, 25, 15], tookPart: 200, everyone: 8, fourth: 80,
       packs: [["weekly"], ["daily", "normal"], ["daily"]], next: [200], growth: 0, share: [0, 0, 0] },
  d: { top: [500, 300, 200], topGrowth: [30, 12, 8], tookPart: 100, everyone: 4, fourth: 80,
       packs: [["daily"], ["daily"], ["daily"]], next: [100], growth: 0, share: [0, 0, 0] },
  // The Monday Relay pays no prizes from here (the game pays the race money as in any lobby race); only so standings()
  // works on its boards
  m: { top: [0, 0, 0], topGrowth: [0, 0, 0], tookPart: 0, everyone: 0, fourth: 80,
       packs: [[], [], []], next: [0], growth: 0, share: [0, 0, 0] }
};

module.exports = async ({ params, context, logger }) => {
  const action = String(params.action || "");
  let payload = {};
  if (params.payload) {
    try { payload = JSON.parse(params.payload); } catch (e) { throw new Error("Bad payload"); }
  }
  const api = new DataApi({ accessToken: context.serviceToken });
  const me = context.playerId;
  if (!me) throw new Error("No player");
  const now = Date.now();

  switch (action) {
    case "status": return await status(api, context, me, payload, now, logger);
    case "start": await refuseBanned(api, context, me, now, logger); return await start(api, context, me, payload, now, logger);
    case "submit": return await submit(api, context, me, payload, now, logger);
    case "dnf": return await dnf(api, context, me, payload, now);
    case "board": return await board(api, context, me, payload, now);
    case "replays": return await replays(api, context, me, payload, now);
    case "claim": return await claim(api, context, me, now, logger);
    case "recent": return await recent(api, context, me, payload, now, logger);
    case "guessSpot": return await guessSpot(api, context, me, payload, now);
    case "guessSubmit": await refuseBanned(api, context, me, now, logger); return await guessSubmit(api, context, me, payload, now);
    case "guessBoard": return await guessBoard(api, context, me, payload);
    case "guessResult": return await guessResult(api, context, payload);
    case "ranking": return await ranking(api, context, me, now, logger);
    case "rankHistory": return await rankHistory(api, context, payload);
    case "relaySubmit": await refuseBanned(api, context, me, now, logger); return await relaySubmit(api, context, me, payload, now);
    case "relayStatus": return await relayStatus(api, context, payload);
    case "online": return await online(api, context, me, payload, now);
    default: throw new Error("Unknown action " + action);
  }
};

module.exports.params = {
  action: { type: "String", required: true },
  payload: { type: "String", required: false }
};

// ---- Only the newest game may run the contests (2027-01-01, the user: "man inte kan köra daily eller weekly
// competition om man inte har senaste versionen") ----
// The newest version is the latest release on GitHub (the same the game's updater asks for). It is asked for at most
// every VERSION_CHECK_MS and kept in private custom data "contests_meta", key "latest": { version, at }. When GitHub
// can not be reached the last known version is used; with none known yet nobody is stopped.
// "start" refuses a game that is older (or too old to say its version) before the try is used. Handing in a run that
// was already started is never refused. "status" tells the game the newest version, so it can say so on the page.
const RELEASES_URL = "https://api.github.com/repos/Woodyz34/O-Manager-Download/releases/latest";
const VERSION_CHECK_MS = 10 * 60000;
let latestCache = null;   // { version, at } while this copy of the script lives

function versionParts(text) {
  const m = String(text || "").trim().replace(/^v/i, "").replace(/^[. ]+/, "").match(/^[0-9.]+/);
  if (!m) return null;
  const parts = m[0].split(".").filter(x => x !== "").map(x => parseInt(x, 10));
  if (parts.length === 0 || parts.some(x => isNaN(x))) return null;
  while (parts.length < 4) parts.push(0);
  return parts;
}

// True when version a is older than b (1.0 and 1.0.0 count as the same); false when either can not be read
function olderVersion(a, b) {
  const x = versionParts(a), y = versionParts(b);
  if (!x || !y) return false;
  for (let i = 0; i < Math.max(x.length, y.length); i++) {
    const d = (x[i] || 0) - (y[i] || 0);
    if (d !== 0) return d < 0;
  }
  return false;
}

async function latestVersion(api, context, now, logger) {
  if (latestCache && now - latestCache.at < VERSION_CHECK_MS) return latestCache.version;
  let kept = null;
  try {
    const item = await getItem(api, context.projectId, "contests_meta", "latest");
    if (item && item.value) kept = item.value;
  } catch (err) { logger.warning("latestVersion: read " + err); }
  if (kept && now - (kept.at || 0) < VERSION_CHECK_MS) { latestCache = kept; return kept.version || ""; }
  let version = kept ? kept.version || "" : "";
  try {
    const answer = await axios.get(RELEASES_URL, {
      timeout: 4000, headers: { "Accept": "application/vnd.github+json", "User-Agent": "O-Manager-Contests" }
    });
    const tag = answer && answer.data ? answer.data.tag_name : null;
    if (tag && versionParts(tag) && !answer.data.draft && !answer.data.prerelease) version = String(tag).trim().replace(/^v/i, "").replace(/^[. ]+/, "");
  } catch (err) { logger.warning("latestVersion: GitHub " + err); }
  // Also when GitHub did not answer: then it is asked again only after VERSION_CHECK_MS
  latestCache = { version, at: now };
  try { await api.setPrivateCustomItem(context.projectId, "contests_meta", { key: "latest", value: latestCache }); }
  catch (err) { logger.warning("latestVersion: save " + err); }
  return version;
}

// The text starts with "The map of this contest is missing", which games before 2027-01-01 already show as it is
function updateMessage(latest) {
  return "The map of this contest is missing in this version of the game. Update the game to version " + latest +
         " to play the contests: close the game and start it again, or download it from o-manager.se";
}

// ---- Banned players (2027-01-01, the user) ----
// Anders bans from the whole game with the script "Moderation" (Moderation.js), which keeps the list. The game shows a
// banned player a page instead of the game; here a changed game is stopped too. Something wrong with the list stops nobody.
async function refuseBanned(api, context, me, now, logger) {
  let ban = null;
  try {
    const item = await getItem(api, context.projectId, "moderation", "bans");
    const value = item ? (typeof item.value === "string" ? JSON.parse(item.value) : item.value) : null;
    ban = value && value.players ? value.players[me] : null;
  } catch (err) { logger.warning("refuseBanned: " + err); }
  if (ban && ban.until > now) throw new Error("You are banned from O-Manager");
}

// ---- Time: Swedish time (CET/CEST), worked out by hand so it never depends on the server's time zone data ----

function lastSundayUtc(year, month) {      // month 0-11; 01:00 UTC on the last Sunday is when the clocks change
  const d = new Date(Date.UTC(year, month + 1, 0, 1, 0, 0));
  d.setUTCDate(d.getUTCDate() - d.getUTCDay());
  return d.getTime();
}

function swedishOffsetMs(utcMs) {
  const year = new Date(utcMs).getUTCFullYear();
  const summer = utcMs >= lastSundayUtc(year, 2) && utcMs < lastSundayUtc(year, 9);
  return (summer ? 2 : 1) * 3600000;
}

// Swedish wall clock as a Date whose UTC fields are the Swedish ones
function swedish(utcMs) { return new Date(utcMs + swedishOffsetMs(utcMs)); }

// UTC milliseconds of a Swedish wall-clock time
function fromSwedish(year, month, day) {
  const guess = Date.UTC(year, month, day, 0, 0, 0);
  let utc = guess - swedishOffsetMs(guess);
  utc = guess - swedishOffsetMs(utc);
  return utc;
}

function pad(n) { return (n < 10 ? "0" : "") + n; }

// ISO week of a date given by its Swedish wall-clock fields
function isoWeek(local) {
  const d = new Date(Date.UTC(local.getUTCFullYear(), local.getUTCMonth(), local.getUTCDate()));
  const day = d.getUTCDay() || 7;
  d.setUTCDate(d.getUTCDate() + 4 - day);
  const yearStart = Date.UTC(d.getUTCFullYear(), 0, 1);
  return { year: d.getUTCFullYear(), week: Math.ceil(((d.getTime() - yearStart) / 86400000 + 1) / 7) };
}

// The week and the day running at utcMs: { id, startsAt, endsAt } in UTC milliseconds
function periods(utcMs) {
  const local = swedish(utcMs);
  const y = local.getUTCFullYear(), m = local.getUTCMonth(), d = local.getUTCDate();
  const dayStart = fromSwedish(y, m, d);
  const dayEnd = fromSwedish(y, m, d + 1);
  const weekday = local.getUTCDay() || 7;             // Monday 1 ... Sunday 7
  const weekStart = fromSwedish(y, m, d - (weekday - 1));
  const weekEnd = fromSwedish(y, m, d - (weekday - 1) + 7);
  const w = isoWeek(local);
  return {
    w: { id: "w" + w.year + "-" + pad(w.week), startsAt: weekStart, endsAt: weekEnd },
    d: { id: "d" + y + "-" + pad(m + 1) + "-" + pad(d), startsAt: dayStart, endsAt: dayEnd }
  };
}

// When a contest id ends (UTC ms), worked out from the id itself
function endOf(id) {
  let match = /^[dm](\d{4})-(\d{2})-(\d{2})_/.exec(id);
  if (match) return fromSwedish(+match[1], +match[2] - 1, +match[3] + 1);
  match = /^w(\d{4})-(\d{2})_/.exec(id);
  if (match) {
    // Monday of ISO week 1 is the Monday of the week with 4 January in it
    const jan4 = new Date(Date.UTC(+match[1], 0, 4));
    const day = jan4.getUTCDay() || 7;
    const monday = new Date(Date.UTC(+match[1], 0, 4 - (day - 1) + (+match[2] - 1) * 7));
    return fromSwedish(monday.getUTCFullYear(), monday.getUTCMonth(), monday.getUTCDate() + 7);
  }
  return 0;
}

function checkId(id) {
  id = String(id || "");
  const match = /^([wdm])[0-9-]{7,10}_([a-z-]+)$/.exec(id);
  if (!match || kindsOf(match[1]).indexOf(match[2]) < 0) throw new Error("Bad contest id");
  return id;
}

// A number from the contest id, the same every time (the map and the technique of the week)
function seedOf(id) {
  let h = 2166136261;
  for (let i = 0; i < id.length; i++) { h ^= id.charCodeAt(i); h = Math.imul(h, 16777619); }
  return h >>> 0;
}

// ---- Storage ----

async function getItem(api, projectId, customId, key) {
  try {
    const response = await api.getPrivateCustomItems(projectId, customId, [key]);
    const results = response.data && response.data.results ? response.data.results : [];
    const item = results.find(r => r.key === key);
    return item ? { value: item.value, writeLock: item.writeLock } : null;
  } catch (err) {
    if (err && err.response && err.response.status === 404) return null;
    throw err;
  }
}

function emptyBoard() { return { course: null, entries: {} }; }

async function loadBoard(api, context, id) {
  const item = await getItem(api, context.projectId, "contest_" + id, "board");
  if (!item) return { board: emptyBoard(), writeLock: undefined };
  const value = typeof item.value === "string" ? JSON.parse(item.value) : item.value;
  if (!value.entries) value.entries = {};
  return { board: value, writeLock: item.writeLock };
}

// Read, change and write the board; tried again when someone else wrote it in between
async function updateBoard(api, context, id, change, me) {
  for (let attempt = 0; attempt < 6; attempt++) {
    const { board, writeLock } = await loadBoard(api, context, id);
    const result = change(board);
    if (result && result.unchanged) return { board, result };
    try {
      const body = { key: "board", value: board };
      if (writeLock) body.writeLock = writeLock;
      await api.setPrivateCustomItem(context.projectId, "contest_" + id, body);
      if (writeLock || !me) return { board, result };
      // The very first write of a board has no lock to check: two players who start a new contest at the same moment
      // would overwrite each other, and the one who lost their entry could not hand in. Look again that mine is there.
      await new Promise(r => setTimeout(r, 300));
      const now = (await loadBoard(api, context, id)).board;
      if (now.entries[me]) return { board: now, result };
    } catch (err) {
      const status = err && err.response ? err.response.status : 0;
      if (status !== 409 && status !== 412) throw err;
      await new Promise(r => setTimeout(r, 80 + Math.random() * 200));
    }
  }
  throw new Error("The contest is busy, try again");
}

async function loadHistory(api, context, playerId) {
  try {
    const response = await api.getProtectedItems(context.projectId, playerId, ["contests"]);
    const results = response.data && response.data.results ? response.data.results : [];
    const item = results.find(r => r.key === "contests");
    if (!item) return { history: { list: [] }, writeLock: undefined };
    const value = typeof item.value === "string" ? JSON.parse(item.value) : item.value;
    return { history: value && Array.isArray(value.list) ? value : { list: [] }, writeLock: item.writeLock };
  } catch (err) {
    if (err && err.response && err.response.status === 404) return { history: { list: [] }, writeLock: undefined };
    throw err;
  }
}

// Read, change and write my history; tried again when another call of mine wrote it in between (the menu asks for
// prizes while the contests page does too: both used to pay, and a start at the same time could be forgotten).
// change answers false when there is nothing to write.
async function updateHistory(api, context, playerId, change) {
  for (let attempt = 0; attempt < 6; attempt++) {
    const { history, writeLock } = await loadHistory(api, context, playerId);
    if (change(history) === false) return;
    if (history.list.length > HISTORY_KEEP) history.list = history.list.slice(history.list.length - HISTORY_KEEP);
    try {
      const body = { key: "contests", value: history };
      if (writeLock) body.writeLock = writeLock;
      await api.setProtectedItem(context.projectId, playerId, body);
      return;
    } catch (err) {
      const status = err && err.response ? err.response.status : 0;
      if (status !== 409 && status !== 412) throw err;
      await new Promise(r => setTimeout(r, 80 + Math.random() * 200));
    }
  }
  throw new Error("The contest is busy, try again");
}

// The contest is in my history, so its prize is found when it is over
async function rememberContest(api, context, playerId, id) {
  await updateHistory(api, context, playerId, history => {
    if (history.list.some(h => h.id === id)) return false;
    history.list.push({ id, paid: false });
  });
}

// The way round is saved after the result, and a retry of the whole call is answered "Already handed in": so it is
// tried a few times here, and a result never fails because of it
async function saveReplay(api, context, id, me, replay) {
  if (replay.length === 0) return;
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      await api.setPrivateCustomItem(context.projectId, "contest_" + id + "_r", { key: me, value: replay });
      return;
    } catch (err) { await new Promise(r => setTimeout(r, 200 + 300 * attempt)); }
  }
}

// ---- Standings and prizes ----

// Won by points, not by time
function byScore(kind) { const game = kind.split("-")[0]; return game === "rc" || game === "guess"; }

function better(kind, a, b) {        // negative when a is ahead
  if (byScore(kind)) return b.score - a.score;
  return a.seconds - b.seconds;
}

// The finished entries in order with places (a tie shares the place) and prize money
function standings(id, board) {
  const kind = id.substring(id.indexOf("_") + 1);
  const list = [];
  for (const playerId of Object.keys(board.entries)) {
    const e = board.entries[playerId];
    if (e && e.state === "done") list.push({ playerId, name: e.name, score: e.score || 0, seconds: e.seconds || 0, at: e.at || 0 });
  }
  list.sort((a, b) => better(kind, a, b) || a.at - b.at);
  for (let i = 0; i < list.length; i++) {
    list[i].place = i > 0 && better(kind, list[i - 1], list[i]) === 0 ? list[i - 1].place : i + 1;
  }
  const rules = PRIZES[id[0]];
  for (const row of list) {
    row.prize = prize(rules, row.place, list.length);
    row.packs = row.place <= 3 ? rules.packs[row.place - 1] : [];
  }
  return list;
}

function prize(rules, place, players) {
  const round5 = kr => Math.round(kr / 5) * 5;
  const n = Math.max(players, place);
  if (place <= 3) return round5(rules.top[place - 1] + (rules.topGrowth[place - 1] + rules.everyone) * n);
  const last = rules.tookPart + rules.everyone * n;
  const fourth = Math.max(last, prize(rules, 3, n) * rules.fourth / 100);
  if (n <= 4) return round5(last);
  return round5(last + (fourth - last) * (n - place) / (n - 4));
}

function publicRows(list, me) {
  return list.map(r => ({ playerId: r.playerId, name: r.name, score: r.score, seconds: r.seconds, place: r.place, prize: r.prize, packs: r.packs, me: r.playerId === me }));
}

// ---- Actions ----

async function status(api, context, me, payload, now, logger) {
  const p = periods(now);
  const list = [];
  for (const span of ["w", "d"]) for (const kind of KINDS[span])
    if (payload.guess || !isGuess(kind)) list.push({ span, kind, id: p[span].id + "_" + kind });
  const boards = await Promise.all(list.map(async x => {
    try { return (await loadBoard(api, context, x.id)).board; } catch (err) { logger.warning("status: " + x.id + " " + err); return emptyBoard(); }
  }));
  const contests = [];
  for (let i = 0; i < list.length; i++) {
    {
      const { span, kind, id } = list[i];
      const board = boards[i];
      const mine = board.entries[me];
      const facts = courseFacts(board.course);
      let entries = 0;
      for (const key of Object.keys(board.entries)) if (board.entries[key].state === "done") entries++;
      contests.push({
        id, span, kind,
        sprint: isSprint(id),
        startsAt: p[span].startsAt, endsAt: p[span].endsAt,
        seed: seedOf(id),
        technique: seedOf(id + "#tech") % 101,
        course: mine || now > p[span].endsAt ? board.course : null,
        laid: !!board.course,
        length: facts.length,
        controls: facts.controls,
        entries,
        mine: mine ? { state: mine.state, score: mine.score || 0, seconds: mine.seconds || 0 } : null
      });
    }
  }
  try { await cleanUp(api, context, now, logger); } catch (err) { logger.warning("cleanUp: " + err); }
  let latest = "";
  try { latest = await latestVersion(api, context, now, logger); } catch (err) { logger.warning("status: latest " + err); }
  const update = !!latest && (!versionParts(payload.version) || olderVersion(payload.version, latest));
  return { now, contests, prizes: { w: PRIZES.w, d: PRIZES.d }, latest, update };
}

// ---- Clean-up of contests that are over ----

// The contests of the last daysBack days (weekly ones included) that ended more than minAge ms ago
function finishedIds(now, minAge, daysBack) {
  const ids = [];
  const add = periodId => {
    for (const kind of kindsOf(periodId[0])) {
      const id = periodId + "_" + kind;
      if (ids.indexOf(id) < 0 && now > endOf(id) + minAge) ids.push(id);
    }
  };
  for (let k = 1; k <= daysBack; k++) {
    const p = periods(now - k * 86400000);
    add(p.w.id);
    add(p.d.id);
    if (swedish(p.d.startsAt + 43200000).getUTCDay() === 1) add("m" + p.d.id.substring(1));   // a Monday: its relay
  }
  return ids;
}

// Two steps: REPLAY_DAYS after a contest ends its replays and course go; KEEP_DAYS after the end the leaderboard
// goes too. Does at most one contest with something in it per call (and skips up to 8 empty ones), so opening the
// contests page stays quick.
async function cleanUp(api, context, now, logger) {
  const item = await getItem(api, context.projectId, "contests_meta", "cleaned");
  let meta = item ? (typeof item.value === "string" ? JSON.parse(item.value) : item.value) : null;
  if (!meta || !Array.isArray(meta.ids)) meta = { ids: [] };
  if (!Array.isArray(meta.dropped)) meta.dropped = [];

  const todo = [];
  const drops = finishedIds(now, KEEP_DAYS * 86400000, KEEP_DAYS + CLEAN_DAYS);
  for (const id of finishedIds(now, LATE_MINUTES * 60000, CLEAN_DAYS)) {
    if (now <= replaysUntil(id)) continue;     // the GPS routes are still kept
    if (meta.ids.indexOf(id) < 0 && drops.indexOf(id) < 0) todo.push({ id, drop: false });
  }
  for (const id of drops) {
    if (meta.dropped.indexOf(id) < 0) todo.push({ id, drop: true });
  }
  if (todo.length === 0) return;

  for (const t of todo.slice(0, 8)) {
    const { board, writeLock } = await loadBoard(api, context, t.id);
    // Those who did not finish may have a route too (2026-12-03)
    const players = Object.keys(board.entries).filter(key => board.entries[key] && (board.entries[key].state === "done" || board.entries[key].state === "out"));
    if (meta.ids.indexOf(t.id) < 0) {
      for (let i = 0; i < players.length; i += 10) {
        await Promise.all(players.slice(i, i + 10).map(key => deleteItem(api, context, "contest_" + t.id + "_r", key)));
      }
      // Checked, so a delete that silently did nothing is noticed (warning in the Cloud Code logs) and tried again
      if (players.length > 0 && await getItem(api, context.projectId, "contest_" + t.id + "_r", players[0]))
        throw new Error("replays of " + t.id + " were not deleted");
      if (board.course && !t.drop) {
        await updateBoard(api, context, t.id, b => {
          if (!b.course) return { unchanged: true };
          b.course = null;
        });
      }
      meta.ids.push(t.id);
    }
    if (t.drop) {
      if (writeLock) {
        await deleteItem(api, context, "contest_" + t.id, "board");
        if (await getItem(api, context.projectId, "contest_" + t.id, "board")) throw new Error("board of " + t.id + " was not deleted");
      }
      meta.dropped.push(t.id);
    }
    if (writeLock) {
      logger.info("cleanUp: " + t.id + (t.drop ? " deleted" : ", " + players.length + " replays deleted"));
      break;
    }
  }
  if (meta.ids.length > CLEANED_KEEP) meta.ids = meta.ids.slice(meta.ids.length - CLEANED_KEEP);
  if (meta.dropped.length > CLEANED_KEEP) meta.dropped = meta.dropped.slice(meta.dropped.length - CLEANED_KEEP);
  await api.setPrivateCustomItem(context.projectId, "contests_meta", { key: "cleaned", value: meta });
}

async function deleteItem(api, context, customId, key) {
  try {
    await api.deletePrivateCustomItem(key, context.projectId, customId);
  } catch (err) {
    if (err && err.response && err.response.status === 404) return;   // never saved, or already gone
    throw err;
  }
}

// Running now, and of a kind that is still run
function isCurrent(id, now) {
  const p = periods(now);
  const kind = id.substring(id.indexOf("_") + 1);
  return (id.indexOf(p.w.id + "_") === 0 && KINDS.w.indexOf(kind) >= 0) || (id.indexOf(p.d.id + "_") === 0 && KINDS.d.indexOf(kind) >= 0);
}

// The straight-line length (m, start - controls - finish) and the number of controls of a course
function courseFacts(courseJson) {
  if (!courseJson) return { length: 0, controls: 0 };
  try {
    const c = JSON.parse(courseJson);
    const points = [c.start].concat(c.controls || []).concat([c.finish]).filter(x => x && typeof x.e === "number");
    let length = 0;
    for (let i = 1; i < points.length; i++) length += Math.hypot(points[i].e - points[i - 1].e, points[i].n - points[i - 1].n);
    return { length: Math.round(length), controls: (c.controls || []).length };
  } catch (err) { return { length: 0, controls: 0 }; }
}

// Every map of a course: one, or the five of a guess contest
function mapsOf(courseJson) {
  try {
    const c = JSON.parse(courseJson);
    return Array.isArray(c.guess) && c.guess.length > 0 ? c.guess.map(String) : [String(c.mapId || "")];
  } catch (err) { return [""]; }
}

function isGuess(kind) { return kind.split("-")[0] === "guess"; }
function kindOf(id) { return id.substring(id.indexOf("_") + 1); }

async function start(api, context, me, payload, now, logger) {
  const id = checkId(payload.id);
  if (id[0] === "m") throw new Error("Bad contest id");   // the Monday Relay is not started here
  if (!isCurrent(id, now)) throw new Error("This contest is over");
  const latest = await latestVersion(api, context, now, logger);
  if (latest && (!versionParts(payload.version) || olderVersion(payload.version, latest))) throw new Error(updateMessage(latest));
  const name = String(payload.name || "Runner").replace(/[<>\n\r\t]/g, "").trim().substring(0, MAX_NAME) || "Runner";
  const maps = String(payload.maps || "").split(",").map(x => x.trim()).filter(x => x);
  let course = payload.course ? String(payload.course) : "";
  if (course) {
    if (course.length < 10 || course.length > MAX_COURSE_CHARS) throw new Error("Bad course");
    const c = JSON.parse(course);
    if (isGuess(kindOf(id)) !== Array.isArray(c.guess)) throw new Error("Bad course");
    if (Array.isArray(c.guess) && c.guess.length !== GUESS_ROUNDS) throw new Error("Bad course");
  }
  const { board, result } = await updateBoard(api, context, id, b => {
    if (b.entries[me]) return { unchanged: true, error: "You have already run this contest" };
    if (!b.course && !course) return { unchanged: true, error: "The course is not laid yet" };
    const use = b.course || course;
    if (maps.length > 0 && mapsOf(use).some(m => maps.indexOf(m) < 0)) return { unchanged: true, error: "The map of this contest is missing" };
    if (!b.course) b.course = course;
    b.entries[me] = { name, state: "started", at: now };
  }, me);
  if (result && result.error) throw new Error(result.error);
  // The try is used now, so the course is sent whatever happens here; submit tries this again
  try { await rememberContest(api, context, me, id); } catch (err) { logger.warning("start: history " + id + " " + err); }
  return { course: board.course };
}

async function submit(api, context, me, payload, now, logger) {
  const id = checkId(payload.id);
  if (id[0] === "m") throw new Error("Bad contest id");   // the Monday Relay hands in with relaySubmit
  const end = endOf(id);
  if (end > 0 && now > end + LATE_MINUTES * 60000) throw new Error("Too late to hand in");
  const score = Math.max(0, Math.min(1000000, Math.round(Number(payload.score) || 0)));
  const seconds = Math.max(0, Math.min(86400 * 3, Math.round(Number(payload.seconds) || 0)));
  const replay = payload.replay ? String(payload.replay) : "";
  if (replay.length > MAX_REPLAY_CHARS) throw new Error("Replay too big");
  const { board, result } = await updateBoard(api, context, id, b => {
    const e = b.entries[me];
    if (!e) return { unchanged: true, error: "Start the contest first" };
    if (e.state === "done" || e.state === "out") return { unchanged: true, error: "Already handed in" };
    e.state = "done";
    e.score = score;
    e.seconds = seconds;
    e.at = now;
  });
  if (result && result.error) throw new Error(result.error);
  await saveReplay(api, context, id, me, replay);
  try { await rememberContest(api, context, me, id); } catch (err) { logger.warning("submit: history " + id + " " + err); }
  return { rows: publicRows(standings(id, board), me) };
}

// A run that ended without a result: its route is kept for the replays (2026-12-03, the user: "DNF ... deras path
// också ska sparas"). The entry turns "out", so the others see the DNF at once, and it can never be handed in later.
async function dnf(api, context, me, payload, now) {
  const id = checkId(payload.id);
  if (id[0] === "m") throw new Error("Bad contest id");
  const end = endOf(id);
  if (end > 0 && now > end + LATE_MINUTES * 60000) throw new Error("Too late to hand in");
  const replay = payload.replay ? String(payload.replay) : "";
  if (replay.length > MAX_REPLAY_CHARS) throw new Error("Replay too big");
  const { result } = await updateBoard(api, context, id, b => {
    const e = b.entries[me];
    if (!e) return { unchanged: true, error: "Start the contest first" };
    if (e.state === "done") return { unchanged: true, error: "Already handed in" };
    if (e.state === "out") return { unchanged: true, error: "Already handed in" };
    e.state = "out";
    e.at = now;
  });
  if (result && result.error) throw new Error(result.error);
  await saveReplay(api, context, id, me, replay);
  return { ok: true };
}

async function mayLook(api, context, me, id, now) {
  const { board } = await loadBoard(api, context, id);
  const mine = board.entries[me];
  const over = endOf(id) > 0 && now > endOf(id);
  // A started run counts as your try even when it never finished (a crash, or leaving), so it opens the board too
  // (2026-11-20, the user)
  if (!mine && !over) throw new Error("Run the contest first");
  return board;
}

async function board(api, context, me, payload, now) {
  const id = checkId(payload.id);
  const b = await mayLook(api, context, me, id, now);
  const over = now > endOf(id);
  const rows = publicRows(standings(id, b), me);
  // Started but no result: "Did not finish" at the bottom, for everyone, so all can see who ran but did not finish
  // (2026-11-24, the user). While the contest runs another player counts as out only RUNNING_MINUTES after the start,
  // since they may still be running
  for (const playerId of Object.keys(b.entries)) {
    const e = b.entries[playerId];
    if (!e || e.state === "done") continue;
    if (!over && playerId !== me && e.state !== "out" && now - (e.at || 0) < RUNNING_MINUTES * 60000) continue;
    rows.push({ playerId, name: e.name, score: 0, seconds: 0, place: 0, prize: 0, packs: [], dnf: true, me: playerId === me });
  }
  return { rows, course: b.course, over, sprint: isSprint(id), endsAt: endOf(id), replaysUntil: replaysUntil(id) };
}

async function replays(api, context, me, payload, now) {
  const id = checkId(payload.id);
  await mayLook(api, context, me, id, now);
  const players = String(payload.players || "").split(",").map(s => s.trim()).filter(s => /^[A-Za-z0-9_-]{1,64}$/.test(s)).slice(0, MAX_REPLAY_PLAYERS);
  const out = {};
  if (players.length === 0) return { replays: out };
  try {
    const response = await api.getPrivateCustomItems(context.projectId, "contest_" + id + "_r", players);
    const results = response.data && response.data.results ? response.data.results : [];
    for (const item of results) out[item.key] = typeof item.value === "string" ? item.value : JSON.stringify(item.value);
  } catch (err) {
    if (!(err && err.response && err.response.status === 404)) throw err;
  }
  return { replays: out };
}

async function claim(api, context, me, now, logger) {
  const { history } = await loadHistory(api, context, me);
  const found = {};      // contest id -> what it gives, or null when its board is gone
  for (const h of history.list) {
    if (h.paid) continue;
    const end = endOf(h.id);
    if (end <= 0 || now <= end + LATE_MINUTES * 60000) continue;   // late runs may still come in
    let list = [];
    let gone = false;
    try {
      const loaded = await loadBoard(api, context, h.id);
      gone = !loaded.writeLock;                 // deleted KEEP_DAYS after the end: too late for its prize
      list = standings(h.id, loaded.board);
    } catch (err) { logger.warning("claim: " + h.id + " " + err); continue; }
    if (gone) { found[h.id] = null; continue; }
    const row = list.find(r => r.playerId === me);
    found[h.id] = { id: h.id, sprint: isSprint(h.id), place: row ? row.place : 0, of: list.length, prize: row ? row.prize : 0, packs: row ? row.packs : [], finished: !!row };
  }
  // Marked as paid in one go: only what this call marks is paid out by it
  let paid = [];
  if (Object.keys(found).length > 0) {
    await updateHistory(api, context, me, fresh => {
      paid = [];
      let changed = false;
      for (const h of fresh.list) {
        if (h.paid || !(h.id in found)) continue;
        h.paid = true;
        changed = true;
        if (found[h.id]) paid.push(found[h.id]);
      }
      return changed;
    });
  }
  // The game claims every time the main menu opens, so this keeps the world ranking (and everyone's ranking
  // history) up to date once a day even when nobody opens the ranking page
  try { await updateRanking(api, context, now, logger); } catch (err) { logger.warning("updateRanking: " + err); }
  return { paid };
}

// The contests that ended lately and still have their GPS routes (daily 7 days, weekly 30 days), newest first, each
// with its winner, how many finished and my own place. Opened from the contests page ("Results") and from the prize
// pop-up, so the players can go through the leaderboard and the routes after they got their prizes (2026-11-24).
async function recent(api, context, me, payload, now, logger) {
  const { history } = await loadHistory(api, context, me);
  const ran = history.list.map(h => h.id);
  const days = Math.max(REPLAY_DAYS.d, REPLAY_DAYS.w) + 7;
  const ids = finishedIds(now, 0, days).filter(id => {
    if (now > replaysUntil(id)) return false;
    if (id[0] === "m") return false;   // the Monday Relay is not a contest of the contests page
    if (isGuess(kindOf(id)) && !payload.guess) return false;
    const kind = id.substring(id.indexOf("_") + 1);
    return KINDS[id[0]].indexOf(kind) >= 0 || ran.indexOf(id) >= 0;
  });
  ids.sort((a, b) => endOf(b) - endOf(a));
  const out = [];
  for (let i = 0; i < ids.length; i += 10) {
    const part = ids.slice(i, i + 10);
    const loaded = await Promise.all(part.map(async id => {
      try { return await loadBoard(api, context, id); } catch (err) { logger.warning("recent: " + id + " " + err); return null; }
    }));
    for (let k = 0; k < part.length; k++) {
      const id = part[k];
      const kind = id.substring(id.indexOf("_") + 1);
      const item = loaded[k];
      const took = ran.indexOf(id) >= 0;
      if (!item || !item.writeLock) {
        if (took) out.push({ id, span: id[0], kind, sprint: isSprint(id), endsAt: endOf(id), replaysUntil: replaysUntil(id), entries: 0, winner: null, mine: { place: 0, finished: false } });
        continue;
      }
      const list = standings(id, item.board);
      if (list.length === 0 && !took) continue;
      const row = list.find(r => r.playerId === me);
      const win = list[0];
      out.push({
        id, span: id[0], kind, sprint: isSprint(id), endsAt: endOf(id), replaysUntil: replaysUntil(id),
        entries: list.length,
        winner: win ? { name: win.name, score: win.score, seconds: win.seconds } : null,
        mine: took ? (row ? { place: row.place, score: row.score, seconds: row.seconds, finished: true } : { place: 0, finished: false }) : null
      });
    }
  }
  return { contests: out };
}

// ---- World ranking (2026-11-24, the user: "vem är den bästa spelaren i O-Manager") ----
//
// Every weekly and daily contest that is over gives each player who finished it points:
//   races and 3D runs        100 * winner's time / own time       (the winner 100, twice the winner's time 50)
//   route choice game        100 * own score / winner's score (also "Where did you start?")
// so the gap to the winner counts, not only the place. A contest counts only when at least RANK_MIN_FINISHERS
// finished (winning alone is no feat). A weekly contest weighs RANK_WEIGHT.w (2), a daily one RANK_WEIGHT.d (1).
//
// A player's points in a list are the weighted average of their contests in the list during the last RANK_DAYS (30)
// days, but divided by at least RANK_FULL (4): with less weight than that the missing part counts as 0, so one lucky
// win is not enough to top the list (one daily win alone gives 25). From 4 dailies, or 2 weeklies, it is the plain
// average.
//   Lists: rc, race, run (each game), and each game on forest and on sprint maps ("rc-forest" ...).
//   overall = the average of the games (a game never played counts as 0): the best all-round player. A game without any
//   contest in the window yet ("Where did you start?" the first days) is left out of it for everyone.
//
// The ranking is worked out again once a day, when the daily contest is final (3 hours after midnight, when late
// runs are in): the first "ranking" or "claim" call after that does it. Each player's places and points of that day
// are then added to their ranking history (kept for years, for the line chart).

const RANK_DAYS = 30;
const RANK_WEIGHT = { d: 1, w: 2, m: 2 };
const RANK_FULL = 4;
const RANK_MIN_FINISHERS = 2;
const RANK_LOADS_PER_CALL = 400;   // contest boards read per call (the first time reads 30 days back, ~250 boards, most of them empty)
const RANK_TOP = 200;              // rows sent per list (plus my own row)
const RANK_HIST_SHARDS = 32;
const RANK_HIST_KEEP = 3650;       // days of history per player
const RANK_GAMES = ["rc", "race", "run", "guess"];
// "relay": the Monday Relay (2026-11-29, the user), its own lists; it is not part of "overall" (the contest games)
const RANK_LISTS = ["overall", "rc", "race", "run", "rc-forest", "rc-sprint", "race-forest", "race-sprint", "run-forest", "run-sprint",
  "guess", "guess-forest", "guess-sprint", "relay", "relay-forest", "relay-sprint"];

function gameOf(id) { return id.substring(id.indexOf("_") + 1).split("-")[0]; }
// Wins by list (2026-11-26): x.k[list] = [weekly, daily] for "rc", "rc-forest", "rc-sprint", "race", ... "run-sprint"
function addWin(x, type, game, sprint) {
  if (!x.k) x.k = {};
  const i = type === "d" ? 1 : 0;   // the Monday Relay counts with the weekly wins of its own list
  for (const key of [game, game + "-" + (sprint ? "sprint" : "forest")]) {
    const a = x.k[key] || (x.k[key] = [0, 0]);
    a[i]++;
  }
}
function winsOf(x) { return x && x.k ? x.k : {}; }
function round1(x) { return Math.round(x * 10) / 10; }

// The last day whose daily contest is final: { id: "2026-11-23", end: UTC ms of its end }
function lastRankDay(now) {
  const running = periods(now - LATE_MINUTES * 60000).d;
  const prev = periods(running.startsAt - 1).d;
  return { id: prev.id.substring(1), end: running.startsAt };
}

// Each finisher's ranking points in one contest, or null when the contest does not count
function contestPoints(id, list) {
  if (list.length < RANK_MIN_FINISHERS) return null;
  const rc = byScore(gameOf(id));
  const best = rc ? list[0].score : list[0].seconds;
  if (!(best > 0)) return null;
  return list.map(r => {
    let pts = 0;
    if (rc) pts = 100 * r.score / best;
    else if (r.seconds > 0) pts = 100 * best / r.seconds;
    return [r.playerId, Math.round(Math.max(0, Math.min(100, pts)) * 100) / 100, r.place];
  });
}

async function loadRankItem(api, context, customId, key) {
  const item = await getItem(api, context.projectId, customId, key);
  if (!item) return { value: null, writeLock: undefined };
  return { value: typeof item.value === "string" ? JSON.parse(item.value) : item.value, writeLock: item.writeLock };
}

// All lists from the contests in the window. prev: the lists of the last update, for the change in place.
function computeLists(contests, names, prev) {
  const per = {};
  const add = (pid, key, w, pts) => {
    const p = per[pid] || (per[pid] = {});
    const a = p[key] || (p[key] = { w: 0, wp: 0, c: 0 });
    a.w += w; a.wp += w * pts; a.c++;
  };
  for (const c of contests) {
    for (const [pid, pts] of c.rows) {
      add(pid, c.g, c.w, pts);
      add(pid, c.g + "-" + (c.s ? "sprint" : "forest"), c.w, pts);
    }
  }
  const value = a => a.wp / Math.max(a.w, RANK_FULL);
  const played = RANK_GAMES.map(g => contests.some(c => c.g === g));
  const games = Math.max(1, played.filter(x => x).length);
  const lists = {};
  for (const key of RANK_LISTS) {
    const rows = [];
    for (const pid of Object.keys(per)) {
      const p = per[pid];
      if (key === "overall") {
        const parts = RANK_GAMES.map(g => p[g] ? round1(value(p[g])) : 0);
        const c = RANK_GAMES.reduce((sum, g) => sum + (p[g] ? p[g].c : 0), 0);
        rows.push({ p: pid, n: names[pid] ? names[pid].n : "Runner", pts: round1(parts.reduce((sum, x) => sum + x, 0) / games), c, parts });
      } else if (p[key]) {
        const a = p[key];
        rows.push({ p: pid, n: names[pid] ? names[pid].n : "Runner", pts: round1(value(a)), avg: round1(a.wp / a.w), c: a.c });
      }
    }
    rows.sort((a, b) => b.pts - a.pts || b.c - a.c || (a.n < b.n ? -1 : a.n > b.n ? 1 : 0));
    const was = {};
    if (prev && prev[key]) for (const r of prev[key]) was[r.p] = r.place;
    for (let i = 0; i < rows.length; i++) {
      rows[i].place = i > 0 && rows[i - 1].pts === rows[i].pts ? rows[i - 1].place : i + 1;
      rows[i].was = was[rows[i].p] || 0;
    }
    lists[key] = rows;
  }
  return lists;
}

function histShard(pid) { return seedOf(pid) % RANK_HIST_SHARDS; }

// Brings the ranking up to date when a new day's contests are final. Returns true when it changed it.
async function updateRanking(api, context, now, logger) {
  const day = lastRankDay(now);
  const w = await loadRankItem(api, context, "contests_rank", "window");
  let win = unpackWindow(w.value);
  if (!win || !Array.isArray(win.contests)) win = { day: "", done: [], contests: [], names: {} };
  if (!Array.isArray(win.done)) win.done = [];
  if (!win.names) win.names = {};
  if (win.day === day.id) return false;

  const from = day.end - RANK_DAYS * 86400000;
  const todo = finishedIds(now, LATE_MINUTES * 60000, RANK_DAYS + 8)
    .filter(id => endOf(id) > from && endOf(id) <= day.end && win.done.indexOf(id) < 0);
  const part = todo.slice(0, RANK_LOADS_PER_CALL);
  // Wins of all time (2026-11-24, the user: "hur många gånger man har vunnit"): each player's weekly and daily
  // contest wins, counted once when a contest comes into the ranking (so only contests with 2+ finishers)
  const winsItem = await loadRankItem(api, context, "contests_rank", "wins");
  const wins = winsItem.value && winsItem.value.players ? winsItem.value : { players: {} };
  let winsChanged = false;
  // One-time fill of the wins per list from the contests already in the window (the window covers all of history so far)
  if (wins.v !== 2) {
    for (const c of win.contests) {
      for (const r of c.rows) {
        if (r[2] !== 1) continue;
        const x = wins.players[r[0]] || (wins.players[r[0]] = { w: 0, d: 0 });
        addWin(x, c.id[0], c.g, c.s);
      }
    }
    wins.v = 2;
    winsChanged = true;
  }
  for (let i = 0; i < part.length; i += 20) {
    const ids = part.slice(i, i + 20);
    const loaded = await Promise.all(ids.map(async id => {
      try { return await loadBoard(api, context, id); } catch (err) { logger.warning("ranking: " + id + " " + err); return undefined; }
    }));
    for (let k = 0; k < ids.length; k++) {
      const id = ids[k];
      if (loaded[k] === undefined) continue;          // try again next time
      win.done.push(id);
      if (!loaded[k].writeLock) continue;             // nobody ran it
      const list = standings(id, loaded[k].board);
      const rows = contestPoints(id, list);
      if (!rows) continue;
      const end = endOf(id);
      win.contests.push({ id, end, g: gameOf(id), s: isSprint(id), w: RANK_WEIGHT[id[0]], rows });
      for (const r of list) {
        if (r.place !== 1) continue;
        const x = wins.players[r.playerId] || (wins.players[r.playerId] = { w: 0, d: 0 });
        x[id[0]] = (x[id[0]] || 0) + 1;
        const g = gameOf(id);
        x[g] = (x[g] || 0) + 1;
        addWin(x, id[0], g, isSprint(id));
        winsChanged = true;
      }
      for (const r of list) {
        const old = win.names[r.playerId];
        if (!old || old.at <= end) win.names[r.playerId] = { n: r.name, at: end };
      }
    }
  }
  win.contests = win.contests.filter(c => c.end > from);
  win.done = win.done.filter(id => endOf(id) > from - 10 * 86400000);
  const complete = todo.length <= part.length;
  if (complete) {
    const playing = {};
    for (const c of win.contests) for (const r of c.rows) playing[r[0]] = true;
    for (const pid of Object.keys(win.names)) if (!playing[pid]) delete win.names[pid];
    win.day = day.id;
  }
  const windowBody = { key: "window", value: packWindow(win) };
  if (w.writeLock) windowBody.writeLock = w.writeLock;
  try {
    await api.setPrivateCustomItem(context.projectId, "contests_rank", windowBody);
  } catch (err) {
    const status = err && err.response ? err.response.status : 0;
    if (status === 409 || status === 412) return false;   // someone else is updating it right now
    throw err;
  }
  if (winsChanged) await api.setPrivateCustomItem(context.projectId, "contests_rank", { key: "wins", value: wins });
  if (!complete) return false;

  const before = await loadRankItem(api, context, "contests_rank", "lists");
  const lists = computeLists(win.contests, win.names, before.value ? before.value.lists : null);
  await api.setPrivateCustomItem(context.projectId, "contests_rank", { key: "lists", value: { day: day.id, updatedAt: now, lists } });
  logger.info("ranking: " + day.id + ", " + win.contests.length + " contests, " + lists.overall.length + " players");

  // Today's places and points into each player's history
  const entries = {};
  for (const key of RANK_LISTS) {
    const of = lists[key].length;
    for (const r of lists[key]) {
      const e = entries[r.p] || (entries[r.p] = {});
      e[key] = [r.pts, r.place, of];
    }
  }
  const shards = {};
  for (const pid of Object.keys(entries)) {
    const n = histShard(pid);
    (shards[n] || (shards[n] = [])).push(pid);
  }
  const numbers = Object.keys(shards);
  for (let i = 0; i < numbers.length; i += 8) {
    await Promise.all(numbers.slice(i, i + 8).map(async n => {
      try {
        const item = await loadRankItem(api, context, "contests_rank_hist_" + n, "h");
        const hist = packedHistory(item.value);
        for (const pid of shards[n]) addDay(hist, pid, { d: day.id, n: win.names[pid] ? win.names[pid].n : undefined, r: entries[pid] });
        await api.setPrivateCustomItem(context.projectId, "contests_rank_hist_" + n, { key: "h", value: hist });
      } catch (err) { logger.warning("ranking history " + n + ": " + err); }
    }));
  }
  return true;
}

// ---- Smaller in the cloud (2026-12-31, the user: "så lite data som möjligt") ----
//
// The same information in less than half the room. What was saved before is read, and packed the next time it is
// saved. (A script from before this can not read it, so do not publish an older one again.)

// The window: each player's id once, in "ids"; a row begins with its number there
function packWindow(win) {
  const ids = [], at = {};
  const contests = win.contests.map(c => Object.assign({}, c, { rows: c.rows.map(r => {
    if (at[r[0]] === undefined) at[r[0]] = ids.push(r[0]) - 1;
    return [at[r[0]]].concat(r.slice(1));
  }) }));
  return Object.assign({}, win, { ids, contests });
}

function unpackWindow(stored) {
  if (!stored || !Array.isArray(stored.ids) || !Array.isArray(stored.contests)) return stored;
  const win = Object.assign({}, stored, { contests: stored.contests.map(c => Object.assign({}, c, { rows: c.rows.map(r => [stored.ids[r[0]]].concat(r.slice(1))) })) });
  delete win.ids;
  return win;
}

// The history: { v: 2, lists: [the names of the lists], of: { <day>: [players in each list] },
//   players: { <id>: { n: [[day, name] when the name was new], d: [[day, list, points, place, list, points, place ...]] } } }
function packedHistory(stored) {
  if (stored && stored.v === 2) return stored;
  const hist = { v: 2, lists: [], of: {}, players: {} };
  if (stored && stored.players) for (const pid of Object.keys(stored.players)) for (const x of stored.players[pid]) addDay(hist, pid, x);
  return hist;
}

// x: { d: day, n: name, r: { <list>: [points, place, players in the list] } }
function addDay(hist, pid, x) {
  const p = hist.players[pid] || (hist.players[pid] = { n: [], d: [] });
  const of = hist.of[x.d] || (hist.of[x.d] = []);
  const row = [x.d];
  for (const key of Object.keys(x.r)) {
    let i = hist.lists.indexOf(key);
    if (i < 0) i = hist.lists.push(key) - 1;
    while (of.length <= i) of.push(0);
    of[i] = x.r[key][2];
    row.push(i, x.r[key][0], x.r[key][1]);
  }
  p.d = p.d.filter(d => d[0] !== x.d);
  p.d.push(row);
  if (p.d.length > RANK_HIST_KEEP) p.d = p.d.slice(p.d.length - RANK_HIST_KEEP);
  if (x.n !== undefined && (p.n.length === 0 || p.n[p.n.length - 1][1] !== x.n)) p.n.push([x.d, x.n]);
}

// A player's days as the game reads them
function daysOf(hist, pid) {
  const p = hist.players[pid];
  if (!p) return [];
  let named = 0;
  return p.d.map(row => {
    while (named < p.n.length && p.n[named][0] <= row[0]) named++;
    const r = {};
    for (let i = 1; i < row.length; i += 3) r[hist.lists[row[i]]] = [row[i + 1], row[i + 2], hist.of[row[0]][row[i]]];
    return { d: row[0], n: named > 0 ? p.n[named - 1][1] : undefined, r };
  });
}

async function ranking(api, context, me, now, logger) {
  try { await updateRanking(api, context, now, logger); } catch (err) { logger.warning("updateRanking: " + err); }
  const item = await loadRankItem(api, context, "contests_rank", "lists");
  const stored = item.value || { day: "", updatedAt: 0, lists: {} };
  const winsItem = await loadRankItem(api, context, "contests_rank", "wins");
  const wins = winsItem.value && winsItem.value.players ? winsItem.value.players : {};
  // Each row gets the player's wins: ww weekly, wd daily (all time)
  const withWins = r => {
    if (!r) return null;
    const x = wins[r.p] || {};
    return Object.assign({}, r, { ww: x.w || 0, wd: x.d || 0, wk: winsOf(x) });
  };
  const lists = {}, mine = {}, counts = {};
  for (const key of RANK_LISTS) {
    const rows = stored.lists && stored.lists[key] ? stored.lists[key] : [];
    lists[key] = rows.slice(0, RANK_TOP).map(withWins);
    counts[key] = rows.length;
    mine[key] = withWins(rows.find(r => r.p === me));
  }
  const myWins = wins[me] || {};
  return {
    day: stored.day, updatedAt: stored.updatedAt, me, lists, mine, counts,
    myWins: { ww: myWins.w || 0, wd: myWins.d || 0, rc: myWins.rc || 0, race: myWins.race || 0, run: myWins.run || 0, guess: myWins.guess || 0, wk: winsOf(myWins) },
    rules: { days: RANK_DAYS, weekly: RANK_WEIGHT.w, daily: RANK_WEIGHT.d, full: RANK_FULL, minFinishers: RANK_MIN_FINISHERS }
  };
}

async function rankHistory(api, context, payload) {
  const pid = String(payload.player || "");
  if (!/^[A-Za-z0-9_-]{1,64}$/.test(pid)) throw new Error("Bad player");
  const item = await loadRankItem(api, context, "contests_rank_hist_" + histShard(pid), "h");
  const list = daysOf(packedHistory(item.value), pid);
  const winsItem = await loadRankItem(api, context, "contests_rank", "wins");
  const x = winsItem.value && winsItem.value.players && winsItem.value.players[pid] ? winsItem.value.players[pid] : {};
  return { player: pid, days: list, wins: { ww: x.w || 0, wd: x.d || 0, rc: x.rc || 0, race: x.race || 0, run: x.run || 0, guess: x.guess || 0, wk: winsOf(x) } };
}

// ---- The Monday Relay (2026-11-29, the user: "lägg till detta i world ranking som ett event") ----
//
// A lobby race every Monday at 21:00 Swedish time (MondayRelay.cs in the game). Each team (one player) hands in its
// total time when it has run the last leg. A Monday Relay with at least RANK_MIN_FINISHERS teams counts in the world
// ranking like a weekly contest (weight 2): 100 * winner's time / own time, in the lists "relay", "relay-forest" and
// "relay-sprint". The board is kept like a contest's and cleaned up the same way.

const RELAY_START_HOUR = 21;

function relayStartOf(id) {
  const match = /^m(\d{4})-(\d{2})-(\d{2})_/.exec(id);
  if (!match) return 0;
  return fromSwedish(+match[1], +match[2] - 1, +match[3]) + RELAY_START_HOUR * 3600000;
}

function checkRelayId(id) {
  id = checkId(id);
  if (id[0] !== "m") throw new Error("Bad contest id");
  const match = /^m(\d{4})-(\d{2})-(\d{2})_/.exec(id);
  const local = new Date(Date.UTC(+match[1], +match[2] - 1, +match[3]));
  if (local.getUTCDay() !== 1) throw new Error("Bad contest id");   // only Mondays
  return id;
}

async function relaySubmit(api, context, me, payload, now) {
  const id = checkRelayId(payload.id);
  // A little early is allowed (a test clock a few minutes off); a whole day early is not
  if (now < relayStartOf(id) - 3600000) throw new Error("The relay has not started");
  if (now > endOf(id) + LATE_MINUTES * 60000) throw new Error("Too late to hand in");
  const seconds = Math.max(1, Math.min(86400, Math.round(Number(payload.seconds) || 0)));
  const name = String(payload.name || "Runner").replace(/[<>\n\r\t]/g, "").trim().substring(0, MAX_NAME) || "Runner";
  const { board } = await updateBoard(api, context, id, b => {
    const e = b.entries[me];
    if (e && e.state === "done") return { unchanged: true };   // the first time counts
    b.entries[me] = { name, state: "done", score: 0, seconds, at: now };
  });
  return { rows: publicRows(standings(id, board), me) };
}

async function relayStatus(api, context, payload) {
  const id = checkRelayId(payload.id);
  const { board } = await loadBoard(api, context, id);
  let finished = 0, lastAt = 0;
  for (const key of Object.keys(board.entries)) {
    const e = board.entries[key];
    if (!e || e.state !== "done") continue;
    finished++;
    lastAt = Math.max(lastAt, e.at || 0);
  }
  return { id, finished, lastAt, startsAt: relayStartOf(id) };
}

// ---- "Where did you start?" (2026-12-29, the user) ----
//
// The places of a guess contest, and the leaderboards of the game's own mode played alone: everybody's best result on
// each level, with all five guesses (where, how far off, on which maps).
//   Private custom data "guess_best"      key "<level>": { players: { <playerId>: { n: name, s: score, at, t: maps, l: seconds } } }
//   Private custom data "guess_best_r"    key "<level>_<playerId>": the five rounds of that result

const GUESS_ROUNDS = 5;
const GUESS_MAX = 5000;                 // points a round
// The lists: on each level one for forest maps, one for sprint maps and one for both in the same game, and there all five rounds
// have to be on different maps (2026-12-31, the user). The lists without a kind are those of games from before that: they go on
// as they were for them, and newer games never show them
const GUESS_LEVELS = [];
for (const level of ["easy", "normal", "hard", "extreme"]) GUESS_LEVELS.push(level, level + "-forest", level + "-sprint", level + "-mixed");
const guessNewMaps = level => level.indexOf("-") > 0;
const GUESS_KEEP = 3000;                // players kept on each level
const GUESS_TOP = 200;                  // rows sent at a time
const GUESS_LIMIT = 120;                // only games with 2 minutes a round are on the lists (2026-12-29, the user)

async function guessSpot(api, context, me, payload, now) {
  const id = checkId(payload.id);
  if (!isGuess(kindOf(id))) throw new Error("Bad contest id");
  if (now > endOf(id) + LATE_MINUTES * 60000) throw new Error("Too late to hand in");
  const round = Math.round(Number(payload.round));
  if (!(round >= 1 && round <= GUESS_ROUNDS)) throw new Error("Bad round");
  const mine = { e: Math.round(Number(payload.e)), n: Math.round(Number(payload.n)), yaw: Math.round((Number(payload.yaw) || 0) * 10) / 10 };
  if (!isFinite(mine.e) || !isFinite(mine.n)) throw new Error("Bad place");
  const { board, result } = await updateBoard(api, context, id, b => {
    const e = b.entries[me];
    if (!e || e.state !== "started") return { unchanged: true, error: "Start the contest first" };
    if (!b.spots) b.spots = {};
    if (b.spots[round]) return { unchanged: true };
    b.spots[round] = mine;
  });
  if (result && result.error) throw new Error(result.error);
  return { spot: board.spots[round] };
}

function guessLevel(payload) {
  const level = String(payload.level || "");
  if (GUESS_LEVELS.indexOf(level) < 0) throw new Error("Bad level");
  return level;
}

async function loadGuessBest(api, context, level) {
  const item = await loadRankItem(api, context, "guess_best", level);
  return { best: item.value && item.value.players ? item.value : { players: {} }, writeLock: item.writeLock };
}

// Best first. With the same points the one who got there first is before the others, and a place of its own for each (2026-12-29,
// the user: many will have 25 000 on Easy)
function guessRows(best, me) {
  // (results from before that rule, with another time, are not shown)
  const rows = Object.keys(best.players).filter(p => best.players[p].l === GUESS_LIMIT).map(p => {
    const x = best.players[p];
    return { playerId: p, name: x.n, score: x.s, at: x.at, terrain: x.t || "", limit: x.l || 0, me: p === me };
  });
  rows.sort((a, b) => b.score - a.score || a.at - b.at);
  for (let i = 0; i < rows.length; i++) rows[i].place = i + 1;
  return rows;
}

async function guessSubmit(api, context, me, payload, now) {
  const level = guessLevel(payload);
  const name = String(payload.name || "Runner").replace(/[<>\n\r\t]/g, "").trim().substring(0, MAX_NAME) || "Runner";
  const text = String(payload.rounds || "");
  if (text.length < 2 || text.length > 6000) throw new Error("Bad result");
  if (Math.round(Number(payload.limit) || 0) !== GUESS_LIMIT) return Object.assign(guessAnswer((await loadGuessBest(api, context, level)).best, me, false), { notCounted: true });
  const rounds = JSON.parse(text).rounds;
  if (!Array.isArray(rounds) || rounds.length !== GUESS_ROUNDS) throw new Error("Bad result");
  let score = 0;
  for (const r of rounds) {
    const pts = Math.round(Number(r.pts));
    if (!(pts >= 0 && pts <= GUESS_MAX)) throw new Error("Bad result");
    score += pts;
  }
  if (guessNewMaps(level) && new Set(rounds.map(r => String(r.map || ""))).size < GUESS_ROUNDS)
    return Object.assign(guessAnswer((await loadGuessBest(api, context, level)).best, me, false), { notCounted: true });
  const mine = { n: name, s: score, at: now, t: String(payload.terrain || "").substring(0, 20), l: Math.max(0, Math.min(3600, Math.round(Number(payload.limit) || 0))) };
  for (let attempt = 0; attempt < 6; attempt++) {
    const { best, writeLock } = await loadGuessBest(api, context, level);
    const old = best.players[me];
    if (old && old.l === GUESS_LIMIT && old.s >= score) return guessAnswer(best, me, false);
    // The rounds first: a row on the list always has them
    if (attempt === 0) await api.setPrivateCustomItem(context.projectId, "guess_best_r", { key: level + "_" + me, value: text });
    best.players[me] = mine;
    const rows = guessRows(best, me);
    for (const r of rows.slice(GUESS_KEEP)) delete best.players[r.playerId];
    try {
      const body = { key: level, value: best };
      if (writeLock) body.writeLock = writeLock;
      await api.setPrivateCustomItem(context.projectId, "guess_best", body);
      return guessAnswer(best, me, true);
    } catch (err) {
      const status = err && err.response ? err.response.status : 0;
      if (status !== 409 && status !== 412) throw err;
      await new Promise(r => setTimeout(r, 80 + Math.random() * 200));
    }
  }
  throw new Error("The contest is busy, try again");
}

function guessAnswer(best, me, record) {
  const rows = guessRows(best, me);
  const row = rows.find(r => r.me);
  return { record, place: row ? row.place : 0, of: rows.length, best: row ? row.score : 0 };
}

async function guessBoard(api, context, me, payload) {
  const rows = guessRows((await loadGuessBest(api, context, guessLevel(payload))).best, me);
  const mine = rows.find(r => r.me);
  if (payload.from !== undefined) {
    const from = Math.max(0, Math.round(Number(payload.from) || 0));
    return { rows: rows.slice(from, from + GUESS_TOP), of: rows.length, from, mine: mine || null };
  }
  const top = rows.slice(0, GUESS_TOP);
  if (mine && top.indexOf(mine) < 0) top.push(mine);
  return { rows: top, of: rows.length };
}

async function guessResult(api, context, payload) {
  const level = guessLevel(payload);
  const pid = String(payload.player || "");
  if (!/^[A-Za-z0-9_-]{1,64}$/.test(pid)) throw new Error("Bad player");
  const item = await getItem(api, context.projectId, "guess_best_r", level + "_" + pid);
  return { rounds: !item ? "" : typeof item.value === "string" ? item.value : JSON.stringify(item.value) };
}

// ---- Players online (2026-12-16, the user: "5 people online" on the New competition card) ----
// A game in a lobby sends a heartbeat; its player counts as online for ONLINE_MS after the last one. Since 2026-12-31 only
// they are written down (each write costs): a game on the main menu just asks for the number.
const ONLINE_MS = 3 * 60 * 1000;

// payload.lobby: the player is in a multiplayer lobby or race right now (2026-12-17, Anders: "jag vill bara se hur
// många som är inne i en lobby, inte totalt online"). Each player's entry is { t: last heartbeat ms, l: 1 in a lobby };
// an older entry is the time alone (not in a lobby). The answer: online (everyone) and lobby (those in a lobby).
async function online(api, context, me, payload, now) {
  const inLobby = !!(payload && payload.lobby);
  for (let attempt = 0; attempt < 5; attempt++) {
    const item = await getItem(api, context.projectId, "online", "players");
    let players = {};
    if (item) {
      const value = typeof item.value === "string" ? JSON.parse(item.value) : item.value;
      if (value && typeof value === "object") players = value;
    }
    const fresh = {};
    for (const key of Object.keys(players)) {
      const p = players[key];
      const t = typeof p === "number" ? p : p && typeof p.t === "number" ? p.t : 0;
      if (now - t < ONLINE_MS) fresh[key] = typeof p === "number" ? { t: p, l: 0 } : { t: t, l: p.l ? 1 : 0 };
    }
    if (inLobby) fresh[me] = { t: now, l: 1 };
    else delete fresh[me];
    const count = Object.keys(fresh).length;
    let lobby = 0;
    for (const key of Object.keys(fresh)) if (fresh[key].l) lobby++;
    if (!inLobby && players[me] === undefined) return { online: count, lobby: lobby };
    try {
      const body = { key: "players", value: fresh };
      if (item && item.writeLock) body.writeLock = item.writeLock;
      await api.setPrivateCustomItem(context.projectId, "online", body);
      return { online: count, lobby: lobby };
    } catch (err) {
      const status = err && err.response ? err.response.status : 0;
      if (status !== 409 && status !== 412) throw err;
      await new Promise(r => setTimeout(r, 50 + Math.random() * 150));
    }
  }
  // Busy: the count without my own heartbeat written is still right enough
  return { online: 0, lobby: -1 };
}
