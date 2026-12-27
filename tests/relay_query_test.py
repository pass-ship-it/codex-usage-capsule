"""Read-only settlement reconciliation against synthetic, in-memory records."""
import runpy
import sqlite3
import unittest
from pathlib import Path


probe = runpy.run_path(str(Path(__file__).resolve().parents[1] / 'backend' / 'relay-query.py'))
reconcile = probe['reconcile']


class RelayQueryTest(unittest.TestCase):
    def setUp(self):
        self.db = sqlite3.connect(':memory:')
        self.addCleanup(self.db.close)
        self.db.executescript("""
            CREATE TABLE request_logs (
                id INTEGER PRIMARY KEY, request_id, conversation_id, api_key_id, model,
                requested_at, latency_ms, status, error_code, input_tokens, output_tokens,
                cached_input_tokens, deleted_at, request_kind, cost_usd
            );
            CREATE TABLE api_key_usage_reservations (
                id TEXT PRIMARY KEY, api_key_id, model, created_at, updated_at, status,
                input_tokens, output_tokens, cached_input_tokens, cost_microdollars
            );
            CREATE TABLE api_key_usage_reservation_items (
                reservation_id, limit_id, limit_type, actual_delta, reserved_delta
            );
            CREATE TABLE api_key_limits (
                id INTEGER PRIMARY KEY, api_key_id, limit_window, limit_type, model_filter
            );
            INSERT INTO api_key_limits VALUES
                (1,'key','weekly','cost_usd',NULL),
                (2,'key','weekly','credits',NULL),
                (3,'key','daily','cost_usd',NULL),
                (4,'other','weekly','cost_usd',NULL),
                (5,'key','weekly','cost_usd','example-model');
            INSERT INTO request_logs VALUES
                (1,'resp1','chat','key','example-model','2026-01-01 12:00:08.942000',
                 7050,'success',NULL,100,20,60,NULL,'normal',0.091);
            INSERT INTO api_key_usage_reservations VALUES
                ('reservation1','key','example-model','2026-01-01 12:00:01',
                 '2026-01-01 12:00:08','finalized',100,20,60,91000);
            INSERT INTO api_key_usage_reservation_items VALUES
                ('reservation1',1,'cost_usd',31234,999999),
                ('reservation1',2,'credits',10,55),
                ('reservation1',3,'cost_usd',20000,90000),
                ('reservation1',4,'cost_usd',11000,90000),
                ('reservation1',5,'cost_usd',44000,90000);
        """)

    def check(self, matched=0, micros=0, ids=('resp1',)):
        self.db.execute('PRAGMA query_only=ON')
        try:
            self.assertEqual(reconcile(self.db, 'chat', ids), {'matched': matched, 'micros': micros})
        finally:
            self.db.execute('PRAGMA query_only=OFF')

    def test_only_weekly_actual_delta_once(self):
        self.check(1, 31234, ['resp1', 'resp1', 'unlogged'])
        self.db.execute("UPDATE api_key_usage_reservation_items SET actual_delta=0 WHERE limit_id=1")
        self.check(1, 0)

    def test_sums_only_identified_responses_within_selected_chat(self):
        self.db.executescript("""
            INSERT INTO request_logs VALUES
                (2,'resp2','chat','key','example-model','2026-01-01 12:00:08.950000',
                 7050,'success',NULL,100,21,60,NULL,'normal',0.091);
            INSERT INTO api_key_usage_reservations VALUES
                ('reservation2','key','example-model','2026-01-01 12:00:01',
                 '2026-01-01 12:00:08','finalized',100,21,60,91000);
            INSERT INTO api_key_usage_reservation_items VALUES
                ('reservation2',1,'cost_usd',1000,2000);
        """)
        self.check(1, 31234)
        self.check(2, 32234, ['resp1', 'resp2', 'resp2'])
        self.db.execute("UPDATE request_logs SET conversation_id='other' WHERE id=2")
        self.check(1, 31234, ['resp1', 'resp2'])

    def test_rejects_deleted_and_warmup_requests(self):
        self.db.execute("UPDATE request_logs SET deleted_at='2026-01-04'")
        self.check()
        self.db.execute("UPDATE request_logs SET deleted_at=NULL, request_kind='prewarm'")
        self.check()

    def test_one_request_cannot_claim_multiple_reservations(self):
        self.db.execute("""
            INSERT INTO api_key_usage_reservations VALUES
                ('reservation2','other','example-model','2026-01-01 12:00:01',
                 '2026-01-01 12:00:08','finalized',100,20,60,91000)
        """)
        self.check(1, 31234)
        self.db.execute("UPDATE api_key_usage_reservations SET api_key_id='key'")
        self.check()

    def test_reverse_match_must_exclude_other_chats_competing_for_one_reservation(self):
        self.db.execute("""
            INSERT INTO request_logs VALUES
                (2,'resp2','other','key','example-model','2026-01-01 12:00:08.900000',
                 7000,'success',NULL,100,20,60,NULL,'normal',0.091)
        """)
        self.check()
        self.db.execute("UPDATE request_logs SET request_id='resp1', api_key_id='other' WHERE id=2")
        self.check()

    def test_reservation_must_be_settled_and_consistent(self):
        for column, value in [
            ('status', 'reserved'), ('status', 'settling'), ('status', 'released'),
            ('api_key_id', 'other'), ('model', 'other'), ('input_tokens', 101),
            ('cached_input_tokens', 59), ('output_tokens', 19),
            ('created_at', '2026-01-01 11:59:57'), ('updated_at', '2026-01-01 12:00:07'),
        ]:
            with self.subTest(column=column, value=value):
                self.db.execute('SAVEPOINT change')
                self.db.execute(f'UPDATE api_key_usage_reservations SET {column}=?', (value,))
                self.check()
                self.db.execute('ROLLBACK TO change')
                self.db.execute('RELEASE change')

    def test_invalid_missing_and_ambiguous_deltas(self):
        for value in [None, -1, 0.5, 'invalid']:
            with self.subTest(value=value):
                self.db.execute("UPDATE api_key_usage_reservation_items SET actual_delta=? WHERE limit_id=1", (value,))
                self.check()
        self.db.execute("DELETE FROM api_key_usage_reservation_items WHERE limit_id=1")
        self.check()
        self.db.executemany("INSERT INTO api_key_usage_reservation_items VALUES ('reservation1',1,'cost_usd',?,100)",
                            [(10,), (20,)])
        self.check()

    def test_only_confirmed_released_interruption_counts_as_zero(self):
        self.db.executescript("""
            UPDATE request_logs SET status='error', error_code='interrupted';
            UPDATE api_key_usage_reservations SET status='released', input_tokens=NULL,
                output_tokens=NULL, cached_input_tokens=NULL, cost_microdollars=NULL;
        """)
        self.check()
        self.db.execute("UPDATE api_key_usage_reservation_items SET actual_delta=0 WHERE limit_id=1")
        self.check(1, 0)
        self.db.execute("UPDATE request_logs SET error_code='validation_error'")
        self.check()

    def test_relay_only_requests_require_a_confirmed_key_session_and_thread(self):
        self.db.executescript("""
            ALTER TABLE request_logs ADD COLUMN session_id;
            UPDATE request_logs SET session_id='s';
            INSERT INTO request_logs VALUES
                (2,'resp2','chat','key','example-model','2026-01-01 12:01:08.500000',
                 7000,'success',NULL,150,30,80,NULL,'normal',0.091,'s');
            INSERT INTO api_key_usage_reservations VALUES
                ('reservation2','key','example-model','2026-01-01 12:01:01',
                 '2026-01-01 12:01:08','finalized',150,30,80,91000);
            INSERT INTO api_key_usage_reservation_items VALUES
                ('reservation2',1,'cost_usd',4000,999999);
        """)
        def report():
            return probe['conversation_totals'](self.db, 'chat', ['resp1'])
        self.assertEqual(report(), {'matched': 1, 'micros': 31234,
                                    'supplement': {'matched': 1, 'total': 1, 'micros': 4000}})
        for column, value in [('session_id', 'other'), ('conversation_id', 'other'),
                              ('api_key_id', 'other'), ('model', 'codex-auto-review'),
                              ('request_kind', 'prewarm'), ('status', 'error')]:
            with self.subTest(column=column):
                self.db.execute('SAVEPOINT change')
                self.db.execute(f'UPDATE request_logs SET {column}=? WHERE id=2', (value,))
                self.assertNotIn('supplement', report())
                self.db.execute('ROLLBACK TO change')
                self.db.execute('RELEASE change')
        self.db.execute("UPDATE api_key_usage_reservations SET status='reserved' WHERE id='reservation1'")
        self.assertEqual(report(), {'matched': 0, 'micros': 0})


if __name__ == '__main__':
    unittest.main()
