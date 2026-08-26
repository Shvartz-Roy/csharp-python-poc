import json
import sys
import traceback
from typing import Any


class RequestError(Exception):
    def __init__(self, code: str, message: str) -> None:
        super().__init__(message)
        self.code = code


def handle(method: str, params: Any) -> Any:
    if method == "echo":
        return params

    if method == "add":
        if not isinstance(params, dict):
            raise RequestError("INVALID_INPUT", "params must be a JSON object")

        a = params.get("a")
        b = params.get("b")
        if not isinstance(a, (int, float)) or isinstance(a, bool):
            raise RequestError("INVALID_INPUT", "a must be a number")
        if not isinstance(b, (int, float)) or isinstance(b, bool):
            raise RequestError("INVALID_INPUT", "b must be a number")
        return {"total": a + b}

    if method == "fail":
        raise RequestError("DEMO_FAILURE", "This error was requested by the demo")

    if method == "shutdown":
        return {"shuttingDown": True}

    raise RequestError("UNKNOWN_METHOD", f"Unknown method: {method}")


def make_error(request_id: Any, code: str, message: str) -> dict[str, Any]:
    return {
        "id": request_id,
        "success": False,
        "result": None,
        "error": {"code": code, "message": message},
    }


def main() -> None:
    # stdout is reserved exclusively for one-line JSON protocol messages.
    for line in sys.stdin:
        request_id = None
        should_stop = False

        try:
            request = json.loads(line)
            if not isinstance(request, dict):
                raise RequestError("INVALID_REQUEST", "request must be a JSON object")

            request_id = request.get("id")
            method = request.get("method")
            if not isinstance(request_id, str) or not request_id:
                raise RequestError("INVALID_REQUEST", "id must be a non-empty string")
            if not isinstance(method, str) or not method:
                raise RequestError("INVALID_REQUEST", "method must be a non-empty string")

            result = handle(method, request.get("params"))
            response = {
                "id": request_id,
                "success": True,
                "result": result,
                "error": None,
            }
            should_stop = method == "shutdown"
        except RequestError as exc:
            response = make_error(request_id, exc.code, str(exc))
        except json.JSONDecodeError as exc:
            response = make_error(request_id, "INVALID_JSON", str(exc))
        except Exception as exc:  # Keep implementation details off the protocol.
            traceback.print_exc(file=sys.stderr)
            response = make_error(request_id, "INTERNAL_ERROR", str(exc))

        print(json.dumps(response, separators=(",", ":")), flush=True)

        if should_stop:
            return


if __name__ == "__main__":
    main()
