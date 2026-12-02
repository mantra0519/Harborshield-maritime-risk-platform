# Running HarborShield on AWS

One CloudFormation stack ([`infra/aws/harborshield.yml`](../infra/aws/harborshield.yml)) creates everything the deployment needs. Nothing is clicked together by hand, so the setup can be torn down and rebuilt from the template.

```mermaid
flowchart LR
    gh["GitHub Actions"] -->|"OIDC, no stored keys"| role["IAM deploy role"]
    role -->|"SSM Run Command"| ec2
    user["Visitors"] -->|"80 / 443 only"| eip["Elastic IP<br/>ip.sslip.io"]
    eip --> ec2["EC2 t3.small, Ubuntu 24.04<br/>Docker Compose: Caddy, API,<br/>worker, model service, Postgres"]
    ec2 -->|"pulls tested images"| ghcr["GHCR"]
    ec2 -->|"nightly pg_dump"| s3[("S3 backups<br/>14-day expiry")]
    cw["CloudWatch alarms"] -->|"recover / reboot"| ec2
    cw --> sns["SNS email"]
    budget["AWS Budget"] --> sns
```

## What the stack creates, and why

| Resource | Choice | Reason |
|---|---|---|
| EC2 | t3.small, Ubuntu 24.04, 20 GB encrypted gp3, 2 GB swap | The stack uses about 880 MB with the narrative model loaded. A t3.micro (1 GB) would run it only with the LLM disabled and little headroom. |
| Security group | Inbound 80 and 443 only | No port 22. Administration goes through SSM Session Manager, which is authenticated by IAM and logged. |
| Instance metadata | IMDSv2 required | Blocks the SSRF-to-credentials path that IMDSv1 allows. |
| Deploys | GitHub Actions assumes an IAM role through OIDC, then runs `scripts/deploy.sh` with SSM Run Command | No AWS keys or SSH keys stored in GitHub. The role trusts only this repository's `production` environment and can only send commands to this one instance. |
| HTTPS | Caddy with Let's Encrypt on `<elastic-ip>.sslip.io` | A real certificate without buying a domain. Setting `EnableHttps=false` serves plain HTTP on the IP instead. |
| Images | Pulled from GHCR by commit SHA | The host never compiles anything, and production runs exactly the images CI tested. |
| Backups | Nightly `pg_dump` to a private, encrypted S3 bucket; objects expire after 14 days | Cheap point-in-time copies. The bucket is retained if the stack is deleted. |
| Alarms | System check failure triggers EC2 recover, instance check failure triggers reboot, sustained CPU emails | Self-healing for host faults, and a warning before burstable CPU credits run out. |
| Budget | Monthly cost budget with credits excluded, email at 50% actual and 100% forecast | Free plan credits hide real spend; excluding them shows what the deployment would cost. |

## Cost

On-demand prices in us-east-2 at the time of writing; check the AWS pricing pages before relying on them.

| Item | Rate | Per month |
|---|---|---|
| t3.small | $0.0208 / hour | $15.18 |
| 20 GB gp3 | $0.08 / GB-month | $1.60 |
| Public IPv4 (Elastic IP, attached) | $0.005 / hour | $3.65 |
| S3 backups (a few MB, 14 days) | | under $0.05 |
| CloudWatch (3 alarms), SNS email, 1 budget | within the always-free allowances | $0.00 |
| **Total** | | **about $20.50** |

The account runs on the AWS Free plan, so this is drawn from credits rather than billed. A t3.micro would bring it to about $13, at the cost of disabling case narratives.

## Deploying it

1. In CloudFormation, create a stack from `infra/aws/harborshield.yml`. Set `AlertEmail`; leave the rest at their defaults. Set `CreateGitHubOidcProvider=false` only if the account already has a GitHub OIDC provider.
2. Confirm the two subscription emails from AWS (SNS alarms and the budget).
3. First boot takes about 10 minutes: Docker install, model download, image pull, and a 60-vessel replay. Progress is in `/var/log/harborshield-bootstrap.log` (open a shell with Session Manager).
4. Copy the stack outputs into the GitHub repository variables: `AWS_DEPLOY_ROLE_ARN`, `AWS_INSTANCE_ID`, `AWS_REGION`, `SITE_URL`.

From then on, every merge to `main` that passes CI deploys itself.

## Runbooks

**Open a shell.** EC2 console, select the instance, Connect, Session Manager. No key pair is needed.

**Roll back.** `scripts/deploy.sh` keeps the last healthy SHA and rolls back by itself when the API fails its health check. To pin an older version by hand: `cd /opt/harborshield && sudo ./scripts/deploy.sh <sha>`.

**Restore a backup.**

```bash
aws s3 ls s3://<bucket>/postgres/
```
```bash
aws s3 cp s3://<bucket>/postgres/<file>.dump - | sudo docker compose exec -T postgres pg_restore -U harborshield -d harborshield --clean --if-exists
```

**Read the API key.** `sudo grep DEMO_API_KEY /opt/harborshield/.env`

**Tear down.** Delete the stack. The backup bucket stays (retention policy) and has to be emptied and deleted separately.

## Known limits

* One host, so a host failure means downtime until EC2 recovery completes (minutes). Postgres lives on the same volume as everything else.
* Rollback restores images, not data. Migrations have to stay backward compatible (see [delivery pipeline](architecture.md#6-delivery-pipeline)).
* Let's Encrypt on sslip.io depends on a third-party DNS service. A real domain in Route 53 (about $15 a year plus $0.50 a month for the zone) removes that dependency.

## What would change with real traffic

* **Database:** move Postgres to RDS (PostGIS and pgvector are supported) for managed backups, point-in-time recovery and Multi-AZ.
* **Compute:** run the API and worker on ECS Fargate behind an Application Load Balancer, so deploys are rolling and a single host failure is not an outage.
* **Secrets:** move `.env` values into Secrets Manager or SSM Parameter Store with rotation.
* **Observability:** ship container logs to CloudWatch Logs and point the OpenTelemetry exporter at a collector.
