"""Single read-only Relay Kit 2.0 query. Run over SSH, return aggregates only."""
import json
import sqlite3
import subprocess
import time
from pathlib import Path


# Relay Kit allocates a separate reservation UUID, unrelated to request_id.
# Validate both directions of the match, including other concurrent chats.
# SQLite stores reservation timestamps at second precision, log times at usec.
PAIR = """
    r.api_key_id=l.api_key_id AND r.model=l.model
    AND abs((julianday(l.requested_at)-julianday(r.updated_at))*86400) <= 1.5
    AND abs((julianday(l.requested_at)-julianday(r.created_at))*86400
            - l.latency_ms/1000.0) <= 1.5
    AND ((l.status='success' AND r.status='finalized'
          AND l.input_tokens=r.input_tokens AND l.output_tokens=r.output_tokens
          AND l.cached_input_tokens=r.cached_input_tokens)
         OR (l.status='error' AND l.error_code='interrupted' AND r.status='released'
             AND r.input_tokens IS NULL AND r.output_tokens IS NULL))
"""
RESERVATIONS = """
    SELECT r.id,r.status FROM request_logs l JOIN api_key_usage_reservations r
      ON r.status IN ('finalized','released')
      AND r.updated_at BETWEEN datetime(l.requested_at,'-2 seconds')
                           AND datetime(l.requested_at,'+2 seconds')
      AND """ + PAIR + " WHERE l.id=? LIMIT 2"
REQUESTS = """
    SELECT l.id FROM api_key_usage_reservations r JOIN request_logs l
      ON l.requested_at BETWEEN datetime(r.updated_at,'-2 seconds')
                             AND datetime(r.updated_at,'+2 seconds')
      AND """ + PAIR + " WHERE r.id=? LIMIT 2"
WEEKLY = """
    SELECT i.actual_delta FROM api_key_usage_reservations r
    JOIN api_key_usage_reservation_items i ON i.reservation_id=r.id
    JOIN api_key_limits k ON k.id=i.limit_id AND k.api_key_id=r.api_key_id
    WHERE r.id=? AND k.limit_window='weekly' AND k.limit_type='cost_usd'
      AND k.model_filter IS NULL AND i.limit_type='cost_usd' LIMIT 2
"""


def reconcile(db, thread, ids, anchors=None):
    matched = micros = 0
    used = set()
    for response in dict.fromkeys(ids):
        logs = db.execute("""
            SELECT id,conversation_id,deleted_at,request_kind FROM request_logs
            WHERE request_id=? LIMIT 2
        """, (response,)).fetchall()
        if len(logs) != 1 or logs[0][1:] != (thread, None, 'normal'):
            continue
        log_id = logs[0][0]
        candidates = db.execute(RESERVATIONS, (log_id,)).fetchall()
        if len(candidates) != 1:
            continue
        reservation, status = candidates[0]
        if reservation in used or db.execute(REQUESTS, (reservation,)).fetchall() != [(log_id,)]:
            continue
        items = db.execute(WEEKLY, (reservation,)).fetchall()
        if len(items) != 1:
            continue
        delta = items[0][0]
        if type(delta) is not int or delta < 0 or (status == 'released' and delta != 0):
            continue
        used.add(reservation)
        if anchors is not None and status == 'finalized':
            anchors.add(response)
        matched += 1
        micros += delta
    return {'matched': matched, 'micros': micros}


def conversation_totals(db, thread, ids):
    # Some successful relay requests never make it into token_usage_record.
    # Anchor each extra to a known (key, session) in this very conversation.
    local = set(ids)
    extra = set()
    anchors = set()
    verified = set()
    result = reconcile(db, thread, local, verified)
    rows = db.execute("""
        SELECT request_id,api_key_id,session_id,status,model
        FROM request_logs WHERE conversation_id=? AND request_kind='normal'
          AND deleted_at IS NULL AND session_id IS NOT NULL AND api_key_id IS NOT NULL
    """, (thread,)).fetchall()
    for response, key, session, status, model in rows:
        if response in verified and key and session:
            anchors.add((key, session))
    for response, key, session, status, model in rows:
        if (response and response not in local and (key, session) in anchors
                and status == 'success' and model != 'codex-auto-review'):
            extra.add(response)
    if extra:
        result['supplement'] = {**reconcile(db, thread, extra), 'total': len(extra)}
    return result


def main(payload):
    mount = subprocess.check_output(
        ['docker', 'volume', 'inspect', '-f', '{{.Mountpoint}}', 'codex-relay-kit-data'],
        text=True, timeout=3).strip()
    uri = (Path(mount) / 'store.db').as_uri() + '?mode=ro'
    db = sqlite3.connect(uri, uri=True, timeout=1)
    try:
        db.execute('PRAGMA query_only=ON')
        db.execute('PRAGMA trusted_schema=OFF')
        deadline = time.monotonic() + 4
        db.set_progress_handler(lambda: int(time.monotonic() > deadline), 10000)
        db.execute('BEGIN')
        print(json.dumps(conversation_totals(db, payload['thread'], payload['ids'])))
    finally:
        db.close()
