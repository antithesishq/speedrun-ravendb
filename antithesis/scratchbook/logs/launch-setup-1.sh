snouty --json launch \
  --launcher simulation \
  --param attrs.tool=speedrun --param attrs.customer=ravendb --param attrs.system=ravendb \
  --param attrs.purpose=setup --param attrs.build=current --param attrs.ref=b8441640 \
  --config antithesis/config --duration 5 \
  --source "speedrun-ravendb-current" \
  --test-name "speedrun/ravendb/ravendb@b8441640" \
  --description "speedrun setup #1: first boot of 3-node RavenDB 7.2.7 cluster, network faults only"
