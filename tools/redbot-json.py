#!/usr/bin/env python3
# Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
# This file is part of Vanaheimr Mimir Conformance Tests <https://www.github.com/Vanaheimr/MimirConformanceTests>
#
# Licensed under the Apache License, Version 2.0 (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
#     http://www.apache.org/licenses/LICENSE-2.0
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.

"""
Check one URL with REDbot (~/libs/redbot, tools/build-redbot.sh) and print
what it found as one JSON object - for the tests, which match notes by their
class name, not by their wording.

    ~/libs/redbot/.venv/bin/python -I tools/redbot-json.py URL [HEADER: VALUE]...

REDbot's own command line sends no request headers; a login has to travel as
"Authorization: Basic ...", which this driver hands to HttpResource itself.
REDbot repeats the request for its active checks (ranges, ETag and
Last-Modified validation, content negotiation) with the same headers. Over TLS
it verifies no certificate (thor turns verification off); trust is not what
REDbot is here for.
"""

import json
import sys
from configparser import ConfigParser

import thor
from redbot.resource import HttpResource


def note(n):
    return {
        "id":       type(n).__name__,
        "level":    n.level.value,
        "category": n.category.name,
        "summary":  str(n.summary),
        "subnotes": [note(s) for s in n.subnotes],
    }


def response(fetcher):
    r = fetcher.response
    return {
        "status":      r.status_code_str if fetcher.has_response else None,
        "headers":     [[n.strip(), v.strip()] for (n, v) in r.headers.text] if fetcher.has_response else [],
        "fetch_error": None if fetcher.fetch_error is None else
                       f"{fetcher.fetch_error.desc} ({fetcher.fetch_error.detail})",
    }


def main():
    if len(sys.argv) < 2:
        sys.stderr.write(__doc__)
        sys.exit(2)

    url = sys.argv[1]
    headers = []
    for h in sys.argv[2:]:
        name, _, value = h.partition(":")
        headers.append((name.strip(), value.strip()))

    parser = ConfigParser()
    parser.read_dict({"redbot": {"enable_local_access": "True"}})
    config = parser["redbot"]

    resource = HttpResource(config, descend=False)
    resource.set_request(url, headers=headers)

    @thor.events.on(resource)
    def check_done():
        thor.stop()

    def give_up():
        sys.stderr.write("redbot-json: stopped after 120 seconds\n")
        resource.stop()
        thor.stop()

    thor.schedule(120, give_up)
    resource.check()
    thor.run()

    result = response(resource)
    result["url"] = url
    result["notes"] = [note(n) for n in resource.response.notes]
    result["checks"] = {
        check_id: dict(response(check), notes=[note(n) for n in check.response.notes])
        for (check_id, check) in resource.subreqs.items()
    }
    json.dump(result, sys.stdout, indent=1, ensure_ascii=False)
    sys.stdout.write("\n")


if __name__ == "__main__":
    main()
