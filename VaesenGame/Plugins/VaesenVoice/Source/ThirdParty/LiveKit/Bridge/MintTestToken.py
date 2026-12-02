"""Prints a LiveKit join token for the local development server (VaesenAPI/livekit.yaml). For VaesenLiveKitBridgeTest.

    python MintTestToken.py <identity> [room]

The game never does this: its tokens come from the API (POST /api/voice/join).
"""

import base64
import hashlib
import hmac
import json
import sys
import time

# The local server's key, as in VaesenAPI/livekit.yaml. Not a secret.
API_KEY = "vaesen-dev"
API_SECRET = "vaesen-local-livekit-secret-not-a-secret"


def encode(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def mint(identity: str, room: str) -> str:
    now = int(time.time())
    header = {"alg": "HS256", "typ": "JWT"}
    claims = {
        "iss": API_KEY,
        "sub": identity,
        "name": identity,
        "nbf": now - 10,
        "exp": now + 600,
        "video": {"room": room, "roomJoin": True, "canPublish": True, "canSubscribe": True, "canPublishData": True},
    }
    signed = f"{encode(json.dumps(header).encode())}.{encode(json.dumps(claims).encode())}"
    signature = hmac.new(API_SECRET.encode(), signed.encode(), hashlib.sha256).digest()
    return f"{signed}.{encode(signature)}"


if __name__ == "__main__":
    print(mint(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else "bridge-test"))
