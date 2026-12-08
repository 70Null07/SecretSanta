"""Integration checks against a disposable Compose stack, never a live database.

CI explicitly opts in. Uses the real API, JWT validation and PostgreSQL; no
in-memory provider can validate PostgreSQL locks, cascades or restart recovery.
"""
import concurrent.futures
import datetime as dt
import json
import os
import subprocess
import time
import uuid

if os.environ.get("SECRETSANTA_RUN_INTEGRATION_TESTS") != "1":
    raise SystemExit("Use only with a disposable Compose database; set SECRETSANTA_RUN_INTEGRATION_TESTS=1.")


def command(args, data=None, env=None, required=True):
    result = subprocess.run(args, input=data, text=True, capture_output=True, env=env, timeout=90)
    if required and result.returncode:
        # Do not include command arguments: curl Authorization contains a token.
        raise AssertionError(f"Command failed: {result.stderr[-2000:]}")
    return result


def api(method, path, token=None, body=None, expected=200):
    args = ["docker", "compose", "exec", "-T", "api", "curl", "--silent", "--show-error",
            "--max-time", "20", "-X", method, "-w", "\n%{http_code}", "http://127.0.0.1:8080/" + path]
    if token:
        args += ["-H", "Authorization: Bearer " + token]
    if body is not None:
        args += ["-H", "Content-Type: application/json", "--data-binary", "@-"]
    result = command(args, json.dumps(body) if body is not None else None)
    payload, status = result.stdout.rsplit("\n", 1)
    status = int(status)
    if expected is not None:
        assert status == expected, f"{method} {path}: expected {expected}, got {status}: {payload[:300]}"
    return status, json.loads(payload) if payload else None


def sql(query):
    return command(["docker", "compose", "exec", "-T", "postgres", "psql", "-v", "ON_ERROR_STOP=1",
                    "-U", os.environ.get("POSTGRES_USER", "secretsanta"),
                    "-d", os.environ.get("POSTGRES_DB", "secretsanta"), "-At", "-c", query]).stdout.strip()


def wait_api():
    deadline = time.monotonic() + 60
    while time.monotonic() < deadline:
        result = command(["docker", "compose", "exec", "-T", "api", "curl", "--fail", "--silent",
                          "--max-time", "2", "http://127.0.0.1:8080/health"], required=False)
        if result.returncode == 0:
            return
        time.sleep(1)
    raise AssertionError("API did not recover after restart")


prefix = "test_" + uuid.uuid4().hex[:8]
people = {}
for name in ["admin", "owner", "member", "outsider"]:
    display = prefix + "_" + name
    _, registered = api("POST", "api/auth/register", body={
        "displayName": display, "password": "Integration-Test-Password-123!",
        "isAdmin": True  # must be ignored, including on the first registration
    })
    _, login = api("POST", "api/auth/login", body={
        "identifier": display, "password": "Integration-Test-Password-123!"
    })
    people[name] = {"id": registered["userId"], "name": display, "token": login["token"]}

admin, owner, member, outsider = [people[x] for x in ["admin", "owner", "member", "outsider"]]
api("GET", "api/admin/users", admin["token"], expected=403)
api("GET", "api/admin/users", expected=401)

# Explicitly bootstrap an existing account, then reuse the token issued before
# promotion. Role changes must take effect without issuing a new JWT.
environment = dict(os.environ, ADMIN_USER_ID=str(admin["id"]))
command(["docker", "compose", "up", "-d", "--no-deps", "--force-recreate", "api"], env=environment)
wait_api()
api("GET", "api/admin/users", admin["token"])
api("GET", "api/admin/games", outsider["token"], expected=403)
api("DELETE", "api/admin/games/999999", outsider["token"], expected=403)
print("PASS: explicit bootstrap; anonymous/non-admin access and registration privilege injection rejected")


def update_user(person, *, is_admin=False, blocked=False, expected=200, name=None):
    return api("PUT", f"api/admin/users/{person['id']}", admin["token"], {
        "displayName": name or person["name"], "isAdmin": is_admin, "isBlocked": blocked
    }, expected)


update_user(outsider, is_admin=True)
api("GET", "api/admin/users", outsider["token"])
update_user(outsider)
api("GET", "api/admin/users", outsider["token"], expected=403)
update_user(member, blocked=True)
api("GET", "api/games/user", member["token"], expected=401)
api("POST", "api/auth/login", body={"identifier": member["name"],
    "password": "Integration-Test-Password-123!"}, expected=401)
update_user(member)
api("GET", "api/games/user", member["token"])
update_user(admin, expected=409)
update_user(admin, is_admin=True, blocked=True, expected=409)
update_user(member, name=owner["name"], expected=409)
api("PUT", f"api/admin/users/{member['id']}", outsider["token"],
    {"displayName": member["name"], "isAdmin": True}, expected=403)
_, users = api("GET", f"api/admin/users?search={prefix}", admin["token"])
assert users["total"] == 4 and len(users["items"]) == 4
assert all("passwordHash" not in row for row in users["items"])
print("PASS: role revocation, blocking, unblocking, self-lockout and duplicate identity protection")

# Admin password changes: optional, write-only and protected by server authorization.
old_password = "Integration-Test-Password-123!"
new_password = "Integration-New-Password-456!"
member_path = f"api/admin/users/{member['id']}"
member_update = {"displayName": member["name"], "isAdmin": False, "isBlocked": False}
def login_member(password, expected=200):
    return api("POST", "api/auth/login", body={
        "identifier": member["name"], "password": password}, expected=expected)

api("PUT", member_path, outsider["token"], {**member_update, "newPassword": new_password}, expected=403)
api("PUT", member_path, body={**member_update, "newPassword": new_password}, expected=401)
for invalid in ["short", "x" * 201, " " * 8]:
    api("PUT", member_path, admin["token"], {**member_update, "newPassword": invalid}, expected=400)
for unchanged in [{}, {"newPassword": None}, {"newPassword": ""}]:
    api("PUT", member_path, admin["token"], {**member_update, **unchanged})
login_member(old_password)
api("PUT", member_path, admin["token"], {**member_update, "newPassword": new_password})
login_member(old_password, expected=401)
_, new_login = login_member(new_password)
assert new_login["user"]["userId"] == member["id"]
member["token"] = new_login["token"]
_, users = api("GET", f"api/admin/users?search={prefix}", admin["token"])
assert all("passwordHash" not in row and "newPassword" not in row for row in users["items"])
update_user(member)
login_member(new_password)
print("PASS: optional admin password change, authorization, validation and write-only credentials")


def create_game(suffix, participants=(), auto_start=None):
    _, game = api("POST", "api/games", owner["token"], {
        "name": prefix + "_" + suffix, "giftCost": 1000, "autoStartAt": auto_start})
    game_id = game["gameId"]
    _, invitation = api("POST", f"api/games/{game_id}/invite", owner["token"])
    invite = invitation["inviteToken"]
    for participant in participants:
        api("POST", "api/games/join/" + invite, participant["token"])
    return game_id, invite


def game_state(game_id):
    return api("GET", f"api/games/{game_id}", admin["token"])[1]


def assert_assignments(game_id):
    members = {row["userId"] for row in game_state(game_id)["members"]}
    raw = sql(f'SELECT "GiverUserId", "ReceiverUserId" FROM "SantaAssignments" WHERE "GameId"={game_id}')
    pairs = [tuple(map(int, row.split("|"))) for row in raw.splitlines() if row]
    assert len(pairs) == len(members)
    assert {a for a, _ in pairs} == members == {b for _, b in pairs}
    assert all(a != b for a, b in pairs)


game_id, invite = create_game("removal", [member])
api("POST", f"api/gifts/{game_id}/gifts", member["token"],
    {"giftName": "Book", "deliveryMethod": "Office"})
api("DELETE", f"api/games/{game_id}/participants/{member['id']}", outsider["token"], expected=403)
api("DELETE", f"api/games/{game_id}/participants/{owner['id']}", owner["token"], expected=409)
api("DELETE", f"api/games/{game_id}/participants/{member['id']}", owner["token"])
assert sql(f'SELECT count(*) FROM "UserGifts" WHERE "GameId"={game_id}') == "0"
api("GET", f"api/games/{game_id}", member["token"], expected=403)
api("POST", f"api/gifts/{game_id}/gifts", member["token"],
    {"giftName": "Book", "deliveryMethod": "Office"}, expected=403)
api("POST", "api/games/join/" + invite, member["token"])
api("DELETE", f"api/games/{game_id}/participants/{member['id']}", admin["token"])
api("POST", "api/games/join/" + invite, member["token"])
api("POST", f"api/assignments/draw/{game_id}", outsider["token"], expected=403)
api("POST", f"api/assignments/draw/{game_id}", owner["token"])
api("DELETE", f"api/games/{game_id}/participants/{member['id']}", admin["token"], expected=409)
api("POST", "api/games/join/" + invite, outsider["token"], expected=409)
api("PUT", f"api/games/{game_id}", admin["token"], {"name": "Cannot change", "giftCost": 10}, expected=409)
api("GET", f"api/assignments/giver/{game_id}", admin["token"], expected=403)
assert_assignments(game_id)
print("PASS: organizer/admin removal before draw, wish cleanup, immutable draw and recipient privacy")

race_id, race_invite = create_game("race", [member, outsider])
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
    futures = [
        pool.submit(api, "POST", f"api/assignments/draw/{race_id}", owner["token"], expected=None),
        pool.submit(api, "POST", f"api/assignments/draw/{race_id}", admin["token"], expected=None),
        pool.submit(api, "DELETE", f"api/games/{race_id}/participants/{member['id']}", owner["token"], expected=None),
        pool.submit(api, "POST", "api/games/join/" + race_invite, admin["token"], expected=None)
    ]
    results = [f.result()[0] for f in futures]
assert sorted(results[:2]) == [200, 409], results
assert all(x in [200, 409] for x in results[2:]), results
assert_assignments(race_id)
print("PASS: simultaneous draws, removal and joining leave exactly one assignment per participant")

now = dt.datetime.now(dt.timezone.utc)
past = (now - dt.timedelta(days=1)).isoformat()
future = (now + dt.timedelta(days=2)).astimezone(dt.timezone(dt.timedelta(hours=7))).isoformat()
api("POST", "api/games", owner["token"], {"name": "Past", "giftCost": 100, "autoStartAt": past}, expected=400)
scheduled_id, scheduled_invite = create_game("scheduled", [member], future)
stored = dt.datetime.fromisoformat(game_state(scheduled_id)["autoStartAt"].replace("Z", "+00:00"))
assert stored == dt.datetime.fromisoformat(future)
api("PUT", f"api/games/{scheduled_id}", outsider["token"],
    {"name": "Not allowed", "giftCost": 100}, expected=403)
api("PUT", f"api/games/{scheduled_id}", admin["token"],
    {"name": prefix + "_edited", "giftCost": 2000, "autoStartAt": past}, expected=400)
api("PUT", f"api/games/{scheduled_id}", admin["token"],
    {"name": prefix + "_edited", "giftCost": 2000, "autoStartAt": None})
assert game_state(scheduled_id)["autoStartAt"] is None
api("PUT", f"api/games/{scheduled_id}", owner["token"],
    {"name": prefix + "_edited", "giftCost": 2000, "autoStartAt": future})
waiting_id, waiting_invite = create_game("waiting")
manual_id, _ = create_game("manual", [member])
future_id, _ = create_game("future", [member], future)

# Emulate elapsed deadlines while the server is offline; startup must catch up.
command(["docker", "compose", "stop", "api"])
sql(f"""UPDATE "Games" SET "AutoStartAt"=now()-interval '1 minute'
        WHERE "GameId" IN ({scheduled_id},{waiting_id})""")
command(["docker", "compose", "start", "api"])
wait_api()
deadline = time.monotonic() + 45
while not game_state(scheduled_id)["isDrawn"] and time.monotonic() < deadline:
    time.sleep(1)
assert game_state(scheduled_id)["isDrawn"]
assert not game_state(waiting_id)["isDrawn"]
assert not game_state(manual_id)["isDrawn"] and not game_state(future_id)["isDrawn"]
assert_assignments(scheduled_id)
api("POST", "api/games/join/" + waiting_invite, member["token"])
deadline = time.monotonic() + 45
while not game_state(waiting_id)["isDrawn"] and time.monotonic() < deadline:
    time.sleep(1)
assert game_state(waiting_id)["isDrawn"]
assert_assignments(waiting_id)
command(["docker", "compose", "restart", "api"])
wait_api()
assert_assignments(scheduled_id)
assert_assignments(waiting_id)
print("PASS: UTC conversion, schedule editing/cancellation, restart catch-up, minimum participants and idempotence")

api("DELETE", f"api/admin/games/{game_id}", admin["token"])
assert sql(f'SELECT count(*) FROM "SantaAssignments" WHERE "GameId"={game_id}') == "0"
assert sql(f'SELECT count(*) FROM "UserGames" WHERE "GameId"={game_id}') == "0"
api("POST", "api/games/join/" + invite, member["token"], expected=404)
api("GET", f"api/games/{game_id}", admin["token"], expected=404)
api("GET", "api/games/user", member["token"])
print("PASS: game deletion cascades without deleting user accounts")
print("All game administration integration checks passed.")
