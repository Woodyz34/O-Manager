// Cloud Code script "Moderation" for O-Manager (see Assets/Scripts/Moderation/PlayerBan.cs).
//
// Bans from the whole game for a number of days (2027-01-01, Anders: "att jag kan banna personer från spelet i någon
// dag om dom inte sköter sig"). Only the players in ADMINS can ban and let in again. Who is calling comes from
// the signed-in player's own token, so nobody can pretend to be one of them.
//
// Kept where players can neither read nor write:
//   Private custom data "moderation"   key "bans": { players: { <playerId>: { n: name, at, until, r: reason, c: bans so far } } }
// A ban that is over stays KEEP_DAYS, so one sees that a player has been banned before. Contests.js reads the same
// list and refuses a banned player's contest runs, so it does not help to change the game.
//
// Set up once: Unity Cloud dashboard > Cloud Code > Scripts > Create script, name "Moderation", type API, paste this
// file and publish. The web page does not read the parameters below from the script: add them by hand
// under Script parameters, with the same names and types.
//
// Parameters: action (String, required) and payload (String, JSON, optional).
// Actions:
//   check { was? }                     am I banned? was: the player id that was banned on this computer before, so a new
//                                      nameless player on it is banned too. Answers { admin, now, until, reason, player }
//   list                               (admins) every ban, the ones that are over too
//   ban  { player, name, minutes, reason }  (admins) from now on; a new ban replaces the one before. At least 5
//                                      minutes (2027-01-02, Anders: 15 minutes as a first warning). Game 3.0 sends days
//   lift { player }                    (admins) lets the player in again

const { DataApi } = require("@unity-services/cloud-save-1.4");

// Anders' player ids. A game that is logged in to another account has another id: it is in the game's log after
// "CloudCourses: signed in as".
const ADMINS = [
  "fOeOpjmUbrOZNkjiZxKb3K4oROaM",   // the installed game
  "3Kqr8zxeknQG7MYXq1R4bVIbeev4"    // the Unity Editor (not its clone, which can be banned to try it)
];
const STORE = "moderation", KEY = "bans";
const MINUTE = 60000, DAY = 86400000;
const MIN_MINUTES = 5, MAX_DAYS = 365;
const KEEP_DAYS = 365;
const ID = /^[A-Za-z0-9_-]{1,64}$/;

module.exports = async ({ params, context }) => {
  const me = context.playerId;
  if (!me) throw new Error("No player");
  let payload = {};
  if (params.payload) {
    try { payload = JSON.parse(params.payload) || {}; } catch (e) { throw new Error("Bad payload"); }
  }
  const api = new DataApi({ accessToken: context.serviceToken });
  const now = Date.now();
  const admin = ADMINS.indexOf(me) >= 0;
  const action = String(params.action || "");

  if (action === "check") {
    if (admin) return { admin, now, until: 0 };
    const { players } = await load(api, context);
    let found = null;
    for (const id of [me, String(payload.was || "")]) {
      const ban = Object.prototype.hasOwnProperty.call(players, id) ? players[id] : null;
      if (ban && ban.until > now && (!found || ban.until > found.until)) found = { until: ban.until, reason: ban.r || "", player: id };
    }
    return Object.assign({ admin, now, until: 0 }, found);
  }

  if (["list", "ban", "lift"].indexOf(action) < 0) throw new Error("Unknown action " + action);
  if (!admin) throw new Error("Not allowed");
  if (action === "list") return answer((await load(api, context)).players, now);

  const player = String(payload.player || "");
  if (!ID.test(player)) throw new Error("Bad player");
  if (action === "ban") {
    if (ADMINS.indexOf(player) >= 0) throw new Error("An admin can not be banned");
    const minutes = Math.round(payload.minutes !== undefined ? Number(payload.minutes) : Number(payload.days) * 1440);
    if (!(minutes >= MIN_MINUTES && minutes <= MAX_DAYS * 1440)) throw new Error("Bad number of days");
    return answer(await change(api, context, players => {
      const before = players[player];
      players[player] = { n: clean(payload.name, 24) || "Player", at: now, until: now + minutes * MINUTE, r: clean(payload.reason, 120), c: ((before && before.c) || 0) + 1 };
    }, now), now);
  }
  return answer(await change(api, context, players => {
    if (players[player] && players[player].until > now) players[player].until = now;
  }, now), now);
};

module.exports.params = {
  action: { type: "String", required: true },
  payload: { type: "String", required: false }
};

function clean(text, length) { return String(text || "").replace(/[<>\x00-\x1f]/g, " ").trim().substring(0, length); }

function answer(players, now) {
  const bans = Object.keys(players).map(id => {
    const b = players[id];
    return { player: id, name: b.n, at: b.at, until: b.until, reason: b.r || "", times: b.c || 1 };
  });
  bans.sort((a, b) => b.until - a.until);
  return { now, bans };
}

async function load(api, context) {
  try {
    const response = await api.getPrivateCustomItems(context.projectId, STORE, [KEY]);
    const item = ((response.data && response.data.results) || []).find(r => r.key === KEY);
    const value = item ? (typeof item.value === "string" ? JSON.parse(item.value) : item.value) : null;
    return { players: (value && value.players) || {}, writeLock: item ? item.writeLock : undefined };
  } catch (err) {
    if (err && err.response && err.response.status === 404) return { players: {} };
    throw err;
  }
}

// Read, change and write the list; tried again when it was written in between
async function change(api, context, edit, now) {
  for (let attempt = 0; attempt < 5; attempt++) {
    const { players, writeLock } = await load(api, context);
    edit(players);
    for (const id of Object.keys(players)) if (players[id].until < now - KEEP_DAYS * DAY) delete players[id];
    const body = { key: KEY, value: { players } };
    if (writeLock) body.writeLock = writeLock;
    try {
      await api.setPrivateCustomItem(context.projectId, STORE, body);
      return players;
    } catch (err) {
      const status = err && err.response ? err.response.status : 0;
      if (status !== 409 && status !== 412) throw err;
      await new Promise(r => setTimeout(r, 80 + Math.random() * 200));
    }
  }
  throw new Error("Busy, try again");
}
