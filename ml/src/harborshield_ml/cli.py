from __future__ import annotations

import json

import typer

app = typer.Typer(no_args_is_help=True, add_completion=False)


@app.command()
def dataset() -> None:
    from harborshield_ml.data.ingest import build_dataset

    typer.echo(json.dumps(build_dataset(), indent=2))


@app.command()
def train(track: bool = typer.Option(False, help="Log runs to MLflow")) -> None:
    from harborshield_ml.training import run_all

    typer.echo(json.dumps(run_all(track=track), indent=2))


@app.command()
def replay(
    api: str = typer.Option("http://localhost:8080"),
    api_key: str = typer.Option(..., envvar="HARBORSHIELD_API_KEY"),
    vessels: int = 40,
    anomaly_share: float = 0.25,
) -> None:
    from harborshield_ml.replay import replay as run

    typer.echo(run(api, api_key, vessels, anomaly_share))


@app.command()
def replay_eval(
    api: str = typer.Option("http://localhost:8080"),
    api_key: str = typer.Option(..., envvar="HARBORSHIELD_API_KEY"),
    vessels: int = 40,
    anomaly_share: float = 0.25,
) -> None:
    from harborshield_ml.replay import evaluate_replay

    typer.echo(json.dumps(evaluate_replay(api, api_key, vessels, anomaly_share), indent=2))


@app.command()
def demo_tracks(vessels: int = 400) -> None:
    from harborshield_ml.replay import export_demo_tracks

    typer.echo(f"exported {export_demo_tracks(vessels)} held-out vessel tracks")


if __name__ == "__main__":
    app()
