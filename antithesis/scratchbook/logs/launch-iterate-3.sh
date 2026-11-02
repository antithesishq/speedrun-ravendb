snouty --json launch \
  --launcher simulation \
  --param attrs.tool=speedrun --param attrs.customer=ravendb --param attrs.system=ravendb \
  --param attrs.purpose=iterate --param attrs.build=current --param attrs.ref=b8441640 \
  --config antithesis/config --duration 30 \
  --source "speedrun-ravendb-current" \
  --test-name "speedrun/ravendb/ravendb@b8441640" \
  --description "speedrun iterate #3: full workload (all 6 guarantees, adds 4-6), network faults only"
