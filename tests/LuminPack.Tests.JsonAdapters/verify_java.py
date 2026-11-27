"""Verify the optional Java JSON adapters with the shared public DTO fixture."""

import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from urllib.request import urlopen


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CENTRAL = "https://repo.maven.apache.org/maven2"
ARTIFACTS = (
    ("com/fasterxml/jackson/core", "jackson-annotations", "2.20"),
    ("com/fasterxml/jackson/core", "jackson-core", "2.20.2"),
    ("com/fasterxml/jackson/core", "jackson-databind", "2.20.2"),
    ("com/google/code/gson", "gson", "2.15.0"),
)


def main():
    work = ROOT / ".tmp" / "java-json-adapters"
    work.mkdir(parents=True, exist_ok=True)
    jars = []
    for group, name, version in ARTIFACTS:
        jar = work / f"{name}-{version}.jar"
        if not jar.exists():
            with TemporaryDirectory(dir=work, prefix="download-") as staging:
                temporary = Path(staging) / jar.name
                with urlopen(f"{CENTRAL}/{group}/{name}/{version}/{jar.name}", timeout=30) as response:
                    with temporary.open("wb") as output:
                        shutil.copyfileobj(response, output)
                temporary.replace(jar)
        jars.append(str(jar))

    java = ROOT / "src" / "LuminPack.Java" / "src"
    sources = [*sorted((java / "jackson").rglob("*.java")), *sorted((java / "gson").rglob("*.java")),
               HERE / "Java" / "JsonContractChecks.java"]
    with TemporaryDirectory(dir=work, prefix="classes-") as classes:
        subprocess.run(["javac", "--release", "17", "-encoding", "UTF-8", "-cp", os.pathsep.join(jars),
                        "-d", classes, *sources], check=True)
        subprocess.run(["java", "-cp", os.pathsep.join([classes, *jars]), "JsonContractChecks",
                        HERE / "Fixtures" / "public-envelope.json"], check=True)


if __name__ == "__main__":
    main()
