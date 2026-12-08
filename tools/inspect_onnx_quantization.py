"""Inspect ONNX graph node/attribute metadata without loading weights or installing ONNX.

Minimal read-only protobuf wire reader; reports MatMulNBits bits attributes only.
This is not a general ONNX validator or a proof that every tensor is INT4.
"""
import argparse
from collections import Counter
import json
from pathlib import Path

def integer(data, position):
    value = shift = 0
    while True:
        octet = data[position]
        position += 1
        value |= (octet & 127) << shift
        if not octet & 128:
            return value, position
        shift += 7
        if shift > 63:
            raise ValueError("Invalid protobuf integer")

def fields(data):
    position = 0
    while position < len(data):
        key, position = integer(data, position)
        number, wire = key >> 3, key & 7
        if wire == 0:
            value, position = integer(data, position)
        elif wire == 2:
            size, position = integer(data, position)
            value = data[position:position+size]
            position += size
        elif wire in (1, 5):
            size = 8 if wire == 1 else 4
            value = data[position:position+size]
            position += size
        else:
            raise ValueError("Unsupported protobuf wire type")
        if position > len(data):
            raise ValueError("Truncated protobuf message")
        yield number, value

parser = argparse.ArgumentParser()
parser.add_argument("model", type=Path)
args = parser.parse_args()
graph = next(value for number, value in fields(args.model.read_bytes()) if number == 7)
operators = Counter()
bits = Counter()
for number, node in fields(graph):
    if number != 1:
        continue
    attributes = list(fields(node))
    operator = next(value.decode() for key, value in attributes if key == 4)
    operators[operator] += 1
    if operator == "MatMulNBits":
        for key, attribute in attributes:
            if key == 5:
                values = list(fields(attribute))
                if any(k == 1 and v == b"bits" for k, v in values):
                    bits[next(v for k, v in values if k == 3)] += 1
print(json.dumps({"Nodes": sum(operators.values()), "MatMulNBits": operators["MatMulNBits"],
                  "MatMulNBitsWidths": dict(bits)}, indent=2))
