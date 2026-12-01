from __future__ import annotations

import contextlib
from pathlib import Path

import numpy as np
import onnx
import torch
from skl2onnx import to_onnx
from skl2onnx.common.data_types import FloatTensorType


@contextlib.contextmanager
def _bool_attributes_as_ints():
    original = onnx.helper.make_attribute

    def make_attribute(key, value, *args, **kwargs):
        if isinstance(value, np.ndarray) and value.dtype == np.bool_:
            value = value.astype(np.int64)
        elif (
            isinstance(value, list | tuple)
            and value
            and all(isinstance(v, bool | np.bool_ | np.integer) for v in value)
        ):
            value = [int(v) for v in value]
        return original(key, value, *args, **kwargs)

    onnx.helper.make_attribute = make_attribute
    try:
        yield
    finally:
        onnx.helper.make_attribute = original


def export_sklearn(model, n_features: int, path: Path, options: dict | None = None) -> None:
    with _bool_attributes_as_ints():
        proto = _convert(model, n_features, options)
    onnx.save_model(proto, path)


def _convert(model, n_features: int, options: dict | None):
    return to_onnx(
        model,
        initial_types=[("input", FloatTensorType([None, n_features]))],
        target_opset={"": 17, "ai.onnx.ml": 3},
        options=options,
    )


def export_torch(model: torch.nn.Module, example: np.ndarray, path: Path, output_name: str) -> None:
    model.eval()
    dynamic = {0: "batch"} if example.ndim == 2 else {0: "batch", 1: "steps"}
    torch.onnx.export(
        model,
        (torch.from_numpy(example),),
        str(path),
        input_names=["input"],
        output_names=[output_name],
        dynamic_axes={"input": dynamic, output_name: {0: "batch"}},
        opset_version=17,
        dynamo=False,
    )
    onnx.checker.check_model(onnx.load(str(path)))
