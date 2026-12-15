# Checks that StellarDotnetSdk.Xdr/schemes/*.x are what the stellar-xdr release
# tag in schemes/STELLAR_XDR_VERSION gives once its feature-gated blocks are
# stripped. Without it, bumping the version file without copying the schemas
# (or the other way round) goes unnoticed, and xdr_drift_check.yml then
# compares upstream with a version we do not actually use.
#
# Usage (from this directory, needs git and network access):
#   ruby check_schemes_pin.rb
require "open3"
require "tmpdir"
require_relative "generator/feature_gates"

UPSTREAM = "https://github.com/stellar/stellar-xdr.git"
SCHEMES_DIR = File.expand_path("../schemes", __dir__)
VERSION_FILE = File.join(SCHEMES_DIR, "STELLAR_XDR_VERSION")

def read_normalized(path)
  File.binread(path).gsub("\r\n", "\n")
end

tag = File.read(VERSION_FILE).strip
abort "#{VERSION_FILE} holds '#{tag}', not a release tag such as v30.0" unless tag.match?(/\Av\d+(\.\d+)*\z/)

problems = []
Dir.mktmpdir("stellar-xdr-") do |upstream_dir|
  git_output, status = Open3.capture2e("git", "clone", "--quiet", "--depth", "1", "--branch", tag, UPSTREAM,
                                       upstream_dir)
  abort "Could not clone #{UPSTREAM} at #{tag}:\n#{git_output}" unless status.success?

  upstream_files = Dir.children(upstream_dir).grep(/\.x\z/).sort
  local_files = Dir.children(SCHEMES_DIR).grep(/\.x\z/).sort

  (upstream_files - local_files).each { |name| problems << "#{name}: in #{tag} but not in schemes/" }
  (local_files - upstream_files).each { |name| problems << "#{name}: in schemes/ but not in #{tag}" }

  (upstream_files & local_files).each do |name|
    expected = FeatureGates.strip(read_normalized(File.join(upstream_dir, name)), "#{tag}/#{name}")
    actual = read_normalized(File.join(SCHEMES_DIR, name))
    next if expected == actual

    Dir.mktmpdir("expected-") do |dir|
      expected_path = File.join(dir, name)
      File.binwrite(expected_path, expected)
      diff, = Open3.capture2("diff", "-u", "--label", "#{tag}/#{name} (gates stripped)", "--label", "schemes/#{name}",
                             expected_path, File.join(SCHEMES_DIR, name))
      problems << "#{name}: differs from #{tag}\n#{diff}"
    end
  end
end

if problems.empty?
  puts "schemes/*.x match stellar-xdr #{tag} with feature-gated blocks stripped."
  exit 0
end

warn <<~MSG
  schemes/*.x do not match the stellar-xdr tag in schemes/STELLAR_XDR_VERSION (#{tag}).
  Copy the schemas for that tag as README.md ("Updating XDR schemas") describes, or fix the version file.

  #{problems.join("\n")}
MSG
exit 1
