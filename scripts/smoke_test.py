#!/usr/bin/env python3
"""Pokrenite nakon 'docker compose up': python scripts/smoke_test.py."""
import json
import sys
from urllib import request, error

BASE = 'http://localhost:5080'

def get(path):
    with request.urlopen(BASE + path, timeout=10) as response:
        return response.status, json.load(response)

try:
    status, payload = get('/health')
    assert status == 200 and payload['status'] == 'ok', payload
    print('[OK] API health: 200')
    for path in ['/api/public/nepostojeca-firma/shop/products', '/api/public/nepostojeca-firma/booking/services']:
        try:
            get(path)
            raise AssertionError('Nepoznata firma je dozvoljena!')
        except error.HTTPError as e:
            assert e.code == 404, (path, e.code)
            print('[OK] Nepoznata firma: 404')
    try:
        get('/api/superadmin/companies')
        raise AssertionError('Super Admin bez tokena je dozvoljen!')
    except error.HTTPError as e:
        assert e.code == 401, e.code
        print('[OK] Super Admin bez tokena: 401')
    print('Početni smoke testovi uspješni. Za punu provjeru potrebni su integracijski testovi s bazom.')
except (OSError, AssertionError, KeyError) as exc:
    print(f'[GREŠKA] {exc}', file=sys.stderr)
    sys.exit(1)
