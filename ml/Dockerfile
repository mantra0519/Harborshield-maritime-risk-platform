FROM python:3.12-slim AS build
COPY --from=ghcr.io/astral-sh/uv:0.5 /uv /usr/local/bin/uv
WORKDIR /app
ENV UV_COMPILE_BYTECODE=1 UV_LINK_MODE=copy
COPY pyproject.toml uv.lock ./
RUN uv sync --frozen --no-dev --no-install-project
COPY src ./src
RUN uv sync --frozen --no-dev

FROM python:3.12-slim
RUN useradd --create-home --uid 10001 app
WORKDIR /app
COPY --from=build /app/.venv /app/.venv
COPY --from=build /app/src /app/src
COPY artifacts ./artifacts
COPY reports ./reports
COPY demo ./demo
ENV PATH="/app/.venv/bin:$PATH" PYTHONUNBUFFERED=1 HSML_ARTIFACTS=/app/artifacts HSML_REPORTS=/app/reports
USER app
EXPOSE 8000
HEALTHCHECK --interval=15s --timeout=3s CMD python -c "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8000/healthz')"
CMD ["uvicorn", "harborshield_ml.serving.app:app", "--host", "0.0.0.0", "--port", "8000", "--workers", "2"]
