#!/usr/bin/env bash
# Looks for early signals of a Stellar protocol version above SDK_PROTOCOL.
# New findings go to one open issue with the "protocol-watch" label.
# A finding is reported only once: each one carries a hidden key in the issue.
#
# Needs: gh, jq, curl. Env: GH_TOKEN, GITHUB_REPOSITORY, SDK_PROTOCOL.
# DRY_RUN=true prints the findings and does not touch issues.
set -euo pipefail

SDK_PROTOCOL="${SDK_PROTOCOL:?Set SDK_PROTOCOL to the protocol version the SDK supports}"
REPO="${GITHUB_REPOSITORY:?Set GITHUB_REPOSITORY to owner/name}"
DRY_RUN="${DRY_RUN:-false}"
LABEL="protocol-watch"
UPGRADES_PAGE="https://stellar.org/protocol-upgrades"

keys=()
lines=()
add() { keys+=("$1"); lines+=("$2"); }

major_of() { sed -nE 's/^v?([0-9]+).*/\1/p' <<<"$1"; }

# 1. stellar-core releases, pre-releases included.
check_core_releases() {
  local tag url major
  while read -r tag url; do
    major=$(major_of "$tag")
    if [[ -n "$major" ]] && (( major > SDK_PROTOCOL )); then
      add "core:$tag" "stellar-core release [$tag]($url)"
    fi
  done < <(gh api 'repos/stellar/stellar-core/releases?per_page=30' --jq '.[] | "\(.tag_name) \(.html_url)"')
}

# 2. stellar-xdr tags. The SDK copies its .x files from these tags.
check_xdr_tags() {
  local tag major
  while read -r tag; do
    major=$(major_of "$tag")
    if [[ -n "$major" ]] && (( major > SDK_PROTOCOL )); then
      add "xdr-tag:$tag" "stellar-xdr tag [$tag](https://github.com/stellar/stellar-xdr/releases/tag/$tag)"
    fi
  done < <(gh api 'repos/stellar/stellar-xdr/tags?per_page=30' --jq '.[].name')
}

# 3. Feature flags on stellar-xdr main. A new flag means next-protocol XDR work.
check_xdr_flags() {
  local file flag
  while read -r file; do
    while read -r flag; do
      [[ -z "$flag" || "$flag" == "TEST_FEATURE" ]] && continue
      add "xdr-flag:$flag" "stellar-xdr main: feature flag \`$flag\` in [\`$file\`](https://github.com/stellar/stellar-xdr/blob/main/$file)"
    done < <(gh api "repos/stellar/stellar-xdr/contents/$file?ref=main" -H 'Accept: application/vnd.github.raw+json' \
      | sed -nE 's/^[[:space:]]*#[[:space:]]*if(n?def)?[[:space:]]+([A-Za-z0-9_]+).*/\2/p' | sort -u)
  done < <(gh api 'repos/stellar/stellar-xdr/git/trees/main' --jq '.tree[] | select(.path | endswith(".x")) | .path')
}

# 4. CAP table. Reads rows on stdin.
# Main table:  | [CAP-0081](cap-0081.md) | TBD | Title | Author | Status |
# Other tables | [CAP-0060](cap-0060.md) | Title | Author | Status |
parse_cap_rows() {
  local row cap version status
  while IFS= read -r row; do
    cap=$(grep -oE 'CAP-[0-9]+' <<<"$row" | head -n1)
    status=$(awk -F'|' '{ gsub(/^[ \t]+|[ \t]+$/, "", $(NF-1)); print $(NF-1) }' <<<"$row")
    case "$status" in Final|Rejected|Superseded|Draft) continue ;; esac
    if (( $(awk -F'|' '{ print NF }' <<<"$row") == 7 )); then
      version=$(awk -F'|' '{ gsub(/^[ \t]+|[ \t]+$/, "", $3); print $3 }' <<<"$row")
    else
      version="none"
    fi
    if [[ "$version" =~ ^[0-9]+$ ]] && (( version <= SDK_PROTOCOL )); then
      continue
    fi
    add "cap:$cap:$version:$status" "[$cap](https://github.com/stellar/stellar-protocol/blob/master/core/${cap,,}.md): status **$status**, protocol version **$version**"
  done < <(grep -E '^\|[[:space:]]*\[CAP-[0-9]+\]')
}

check_caps() {
  gh api 'repos/stellar/stellar-protocol/contents/core/README.md' -H 'Accept: application/vnd.github.raw+json' | parse_cap_rows
}

# 5. stellar.org protocol upgrades page: names the next protocol and its vote dates.
check_upgrades_page() {
  local html max
  if ! html=$(curl -fsSL --max-time 30 "$UPGRADES_PAGE"); then
    echo "::warning::Could not read $UPGRADES_PAGE"
    return 0
  fi
  max=$(grep -oE 'Protocol[[:space:]]+[0-9]+' <<<"$html" | grep -oE '[0-9]+' | sort -n | tail -n1 || true)
  if [[ -n "$max" ]] && (( max > SDK_PROTOCOL )); then
    add "page:protocol-$max" "[Protocol upgrades page]($UPGRADES_PAGE) lists **Protocol $max**"
  fi
}

report() {
  local issue existing i new_lines=""
  issue=$(gh issue list -R "$REPO" --label "$LABEL" --state open --json number --jq '.[0].number // empty')
  existing=""
  if [[ -n "$issue" ]]; then
    existing=$(gh issue view "$issue" -R "$REPO" --json body,comments --jq '.body, .comments[].body')
  fi

  for i in "${!keys[@]}"; do
    if ! grep -qF "<!-- ${keys[$i]} -->" <<<"$existing"; then
      new_lines+="- ${lines[$i]} <!-- ${keys[$i]} -->"$'\n'
    fi
  done

  if [[ -z "$new_lines" ]]; then
    echo "No new signals above Protocol $SDK_PROTOCOL."
    return 0
  fi

  local body="New signals above Protocol $SDK_PROTOCOL (the version the SDK supports):"$'\n\n'"$new_lines"
  echo "$body"
  if [[ "$DRY_RUN" == "true" ]]; then
    echo "Dry run: no issue changes."
    return 0
  fi

  if [[ -n "$issue" ]]; then
    gh issue comment "$issue" -R "$REPO" --body "$body"
  else
    gh label create "$LABEL" -R "$REPO" --color 1D76DB --description "New Stellar protocol signals" --force
    body+=$'\n'"Close this issue after you raise \`SDK_PROTOCOL\` in \`.github/workflows/protocol_watch.yml\`."
    gh issue create -R "$REPO" --label "$LABEL" --title "New Stellar protocol signals" --body "$body"
  fi
}

# Allows tests to source this file without running the checks.
if [[ "${BASH_SOURCE[0]}" == "$0" ]]; then
  check_core_releases
  check_xdr_tags
  check_xdr_flags
  check_caps
  check_upgrades_page
  report
fi
