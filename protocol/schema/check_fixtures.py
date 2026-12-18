"""Validate protocol/fixtures against protocol/schema/audioflow-v1.schema.json (a third, independent check).
usage: python -I protocol/schema/check_fixtures.py   (needs: pip install jsonschema)"""
import json, os, sys
from jsonschema import Draft202012Validator

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
schema = json.load(open(os.path.join(root, "schema", "audioflow-v1.schema.json"), encoding="utf-8"))
Draft202012Validator.check_schema(schema)
v = Draft202012Validator(schema)
cases = json.load(open(os.path.join(root, "fixtures", "cases.json"), encoding="utf-8"))
# Rules JSON Schema cannot express (enforced by the parsers, checked by the C#/Kotlin tests instead):
PARSER_ONLY = {"not_json", "too_large"}
SCHEMA_BLIND = {
    "invalid/lone_surrogate.json",    # unpaired surrogate
    "invalid/name_65_emoji.json",     # lengths are UTF-16 units on the wire, code points in JSON Schema
    "invalid/version_float.json",     # JSON Schema treats 1.0 as an integer
    "invalid/version_exponent.json",  # ... and 1e0
}
bad = 0
for c in cases["valid"]:
    errs = list(v.iter_errors(json.load(open(os.path.join(root, "fixtures", c["file"]), encoding="utf-8"))))
    if errs: bad += 1; print("SHOULD PASS", c["file"], errs[0].message)
checked = 0
for c in cases["invalid"]:
    if c["code"] in PARSER_ONLY or c.get("file") in SCHEMA_BLIND: continue
    doc = json.load(open(os.path.join(root, "fixtures", c["file"]), encoding="utf-8"))
    checked += 1
    if v.is_valid(doc): bad += 1; print("SHOULD FAIL", c["file"])
print(f"{len(cases['valid'])} valid accepted, {checked} invalid rejected by the schema; problems: {bad}")
sys.exit(1 if bad else 0)
