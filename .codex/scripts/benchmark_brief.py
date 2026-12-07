"""Compare compact response instructions using live Codex token counters."""

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

TASKS = (
    "Почему StandardScaler для задачи регрессии нужно обучать на X_train? "
    "Покажи минимальный пример со sklearn Pipeline.",
    "Во Flutter после перезапуска корзина показывает количество товаров, "
    "но сумма равна нулю до загрузки меню. Объясни причину и предложи проверку.",
    "Объясни, почему для равномерного распределения MLE границ равны "
    "минимуму и максимуму выборки. Приведи формулу правдоподобия.",
)
BASELINE = (
    "В рабочих сообщениях пиши кратко. Сохраняй точные команды, идентификаторы, "
    "пути, версии и сообщения об ошибках. Поясняй рискованные операции "
    "и ручные действия полностью. Пользовательские документы оформляй обычной прозой."
)
COUNTERS = ("input_tokens", "cached_input_tokens", "output_tokens", "reasoning_output_tokens")


def load_instructions(path):
    sections = path.read_text(encoding="utf-8-sig").split("---", 2)
    if len(sections) != 3 or sections[0].strip() or not sections[2].strip():
        raise ValueError(f"Expected SKILL.md with YAML frontmatter and instructions: {path}")
    return sections[2].strip()


def read_events(stdout):
    usage = None
    replies = []
    for line in stdout.splitlines():
        event = json.loads(line)
        if event["type"] == "item.completed":
            item = event["item"]
            if item["type"] == "agent_message":
                replies.append(item["text"])
        if event["type"] == "turn.completed":
            usage = event["usage"]
    if not replies or not usage or not all(
        isinstance(usage.get(key), int) and usage[key] >= 0
        for key in ("input_tokens", "cached_input_tokens", "output_tokens")
    ):
        raise ValueError("Codex did not return both a final answer and token usage.")
    return {"answer": replies[-1], "usage": {key: usage.get(key) for key in COUNTERS}}


def run_case(codex, model, instructions, task):
    prompt = "\n\n".join(filter(None, (
        "Ответь по приведённым данным. Используй только текст ответа, без инструментов.",
        instructions,
        task,
    )))
    with tempfile.TemporaryDirectory(prefix="codex-brief-") as cwd:
        result = subprocess.run(
            [codex, "exec", "--json", "--ephemeral", "--ignore-user-config",
             "--sandbox", "read-only", "--skip-git-repo-check", "--model", model, "-"],
            cwd=cwd, input=prompt, encoding="utf-8", errors="replace",
            capture_output=True, timeout=180,
        )
    if result.returncode:
        detail = result.stderr.strip().splitlines()
        raise ValueError(f"Codex exit code {result.returncode}. " + "\n".join(detail[-3:]))
    return read_events(result.stdout)


def compare(codex, args, tasks=TASKS):
    instructions = {"baseline": BASELINE if args.baseline == "concise" else "",
                    "compact": load_instructions(args.skill_file)}
    cases = []
    for index, task in enumerate(tasks):
        print(f"Case {index + 1}/{len(tasks)}", file=sys.stderr, flush=True)
        order = tuple(instructions) if index % 2 == 0 else tuple(reversed(instructions))
        cases.append({"task": task, **{
            mode: run_case(codex, args.model, instructions[mode], task) for mode in order
        }})
    totals = {}
    for mode in instructions:
        counters = {}
        for key in COUNTERS:
            values = [case[mode]["usage"][key] for case in cases]
            counters[key] = None if None in values else sum(values)
        counters["total_tokens"] = counters["input_tokens"] + counters["output_tokens"]
        totals[mode] = counters
    percentages = {}
    for key in ("input_tokens", "output_tokens", "total_tokens"):
        base = totals["baseline"][key]
        percentages[key] = round(100 * (base - totals["compact"][key]) / base, 2) if base else None
    return {"model": args.model, "baseline": args.baseline, "skill_file": str(args.skill_file),
            "totals": totals, "reduction_pct": percentages, "cases": cases}


def main():
    local_skill = Path(__file__).resolve().parents[2] / ".agents/skills/harness-brief/SKILL.md"
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", required=True)
    parser.add_argument("--baseline", choices=["normal", "concise"], default="concise")
    parser.add_argument("--skill-file", type=Path, default=local_skill)
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    codex = shutil.which("codex")
    if codex is None:
        parser.exit(1, "Codex CLI was not found on PATH. No token measurements were made.\n")
    try:
        if args.report.exists():
            raise FileExistsError(f"Report already exists: {args.report}")
        if not args.report.parent.is_dir():
            raise FileNotFoundError(f"Report directory does not exist: {args.report.parent}")
        result = compare(codex, args)
        with args.report.open("x", encoding="utf-8") as stream:
            json.dump(result, stream, ensure_ascii=False, indent=2)
            stream.write("\n")
        print(json.dumps({"totals": result["totals"], "reduction_pct": result["reduction_pct"]},
                         indent=2))
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as exc:
        parser.exit(1, f"Benchmark failed: {exc}\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
