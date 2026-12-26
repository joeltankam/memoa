# Cassy on a local Kubernetes cluster

Run the file sample with one background worker and Prometheus metrics. Use a
disposable development cluster and synthetic requests. The Service stays inside
the cluster. The demo has no authentication and never needs production traffic.

## Build and run

From the repository root with .NET 10, Docker and kubectl installed, publish
to an empty directory and build the image from the published output.

```bash
dotnet publish samples/Cassy.Sample.Local -c Release -o artifacts/demo
docker build -t cassy-demo:local -f deploy/demo/Dockerfile artifacts/demo
kubectl kustomize deploy/demo
```

Make the image available to the cluster. For example, run
`kind load docker-image cassy-demo:local` for a default kind cluster.
Check your kubectl context before applying the manifests.

```bash
kubectl create namespace cassy-demo
kubectl -n cassy-demo apply -k deploy/demo
kubectl -n cassy-demo rollout status deployment/cassy-demo
kubectl -n cassy-demo port-forward service/cassy-demo 5080:8080
```

## Observe delivery

In another terminal, generate a request each second for two minutes.

```bash
for i in $(seq 1 120); do curl -fsS http://127.0.0.1:5080/hello; sleep 1; done
curl -fsS http://127.0.0.1:5080/metrics
```

The sample captures only GET requests to `/hello`. Health checks and scrapes
are excluded. The pod runs as a non-root user with a read-only root filesystem.
Captures use a 64 MiB ephemeral volume. Deleting the pod removes its recordings.

## Dashboard

The manifest adds Prometheus pod annotations. If your installation ignores
them, configure a scrape job for `cassy-demo.cassy-demo.svc:8080/metrics`.
Use a 15-second scrape interval. Import [the dashboard](grafana.json) in
Grafana and select the Prometheus data source. Rate panels require multiple
scrapes. Zero-event series can be absent until the first matching event.

The dashboard aggregates Cassy instances in the selected data source. Use
a dedicated development data source or add your own namespace and job labels.
For this single-provider sample, sustained gaps between capture and write rates
can indicate backlog, drops or storage failures. The duration panel includes
retry time for successful writes.

## Cleanup

Stop port forwarding and remove the demo resources.

```bash
kubectl -n cassy-demo delete -k deploy/demo
```
