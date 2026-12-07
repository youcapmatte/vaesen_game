# The NPC director for the deployed test environment (Infra/). Build context: this folder (NpcDirector).
FROM ghcr.io/astral-sh/uv:python3.12-bookworm-slim
WORKDIR /app

# Dependencies first, so the layer is reused until they change.
COPY pyproject.toml uv.lock ./
RUN uv sync --frozen --no-dev

COPY director.py ./
COPY npc_director/ npc_director/
COPY npcs/ npcs/

# Game servers reach it from other machines. Its keys come from the environment (see .env.example).
ENV DIRECTOR_HOST=0.0.0.0
EXPOSE 8765
CMD ["uv", "run", "--frozen", "--no-dev", "director.py"]
