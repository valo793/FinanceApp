ARG PYTHON_IMAGE
FROM ${PYTHON_IMAGE}

RUN apt-get update \
    && apt-get install -y --no-install-recommends openjdk-21-jre-headless \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd --gid 10001 finsync \
    && useradd --uid 10001 --gid 10001 --no-create-home finsync

WORKDIR /opt/financeapp/tools/finance-sync/pipeline
COPY tools/finance-sync/pipeline/requirements.txt tools/finance-sync/pipeline/pyproject.toml ./
COPY tools/finance-sync/pipeline/finsync ./finsync
COPY docs/finance-sync/contracts/import-batch.v1.schema.json /opt/financeapp/docs/finance-sync/contracts/
RUN python -m pip install --no-cache-dir -r requirements.txt . \
    "google-api-python-client==2.166.0" "google-auth-oauthlib==1.2.2"
COPY deploy/finance-sync/gmail-job.py ./gmail-job.py

ENV HOME=/tmp TMPDIR=/tmp PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 \
    SPARK_LOCAL_IP=127.0.0.1 JAVA_TOOL_OPTIONS=-Djava.io.tmpdir=/tmp
USER 10001:10001
ENTRYPOINT ["python", "-m", "finsync"]
