require "fileutils"
require "minitest/autorun"
require "tmpdir"

require "xdrgen"
require_relative "../generator/generator"
require_relative "../generator/preprocessor_check"
require_relative "../generator/feature_gates"

# Match the 4-space indentation used in C# files
Xdrgen::OutputFile.send(:remove_const, :SPACES_PER_INDENT)
Xdrgen::OutputFile.const_set(:SPACES_PER_INDENT, 4)

class GeneratorSnapshotTest < Minitest::Test
  FIXTURES_DIR = File.expand_path("fixtures/xdrgen", __dir__)
  SNAPSHOTS_DIR = File.expand_path("snapshots", __dir__)
  SCHEMES_DIR = File.expand_path("../../schemes", __dir__)
  UPDATE_SNAPSHOTS = ENV["UPDATE_SNAPSHOTS"] == "1"

  def test_fixture_snapshots
    fixtures = fixture_paths
    refute_empty fixtures, "No fixture files were found in #{FIXTURES_DIR}"

    fixtures.each do |fixture_path|
      assert_fixture_snapshot(fixture_path)
    end
  end

  def test_schemes_have_no_preprocessor_directives
    schemes = Dir[File.join(SCHEMES_DIR, "*.x")]
    refute_empty schemes, "No schema files were found in #{SCHEMES_DIR}"

    directives = PreprocessorCheck.find_directives(schemes)
    assert_empty directives, <<~MSG
      xdrgen has no preprocessor and cannot parse these feature-gated blocks.
      Copy the schemas from the stellar-xdr `curr` branch instead (see README.md, "Updating XDR schemas"):
      #{directives.join("\n")}
    MSG
  end

  def test_preprocessor_check_detects_gated_blocks
    Dir.mktmpdir("xdrgen-preprocessor-") do |tmp_dir|
      path = File.join(tmp_dir, "gated.x")
      File.write(path, <<~XDR)
        %#include "xdr/Stellar-types.h"
        enum E
        {
            A = 0
        #ifdef CAP_0084_MUXED_CONTRACT
            ,
            B = 1
        #elif defined(TEST_FEATURE)
            ,
            C = 2
          # endif
        };
      XDR

      assert_equal ["#{path}:5: #ifdef CAP_0084_MUXED_CONTRACT", "#{path}:8: #elif defined(TEST_FEATURE)",
                    "#{path}:11: # endif"],
                   PreprocessorCheck.find_directives([path])
    end
  end

  # xdrgen chokes on any directive, not only the conditional ones; a %-prefixed
  # line is passed through to the output and is not a directive.
  def test_preprocessor_check_detects_any_directive_name
    Dir.mktmpdir("xdrgen-preprocessor-") do |tmp_dir|
      path = File.join(tmp_dir, "directives.x")
      File.write(path, <<~XDR)
        %#include "xdr/Stellar-types.h"
        #include "xdr/Stellar-ledger.h"
        #pragma once
        #error unsupported
        #line 7
        #elifdef CAP_0084_MUXED_CONTRACT
        typedef int Foo;
      XDR

      assert_equal ["#{path}:2: #include \"xdr/Stellar-ledger.h\"", "#{path}:3: #pragma once",
                    "#{path}:4: #error unsupported", "#{path}:5: #line 7",
                    "#{path}:6: #elifdef CAP_0084_MUXED_CONTRACT"],
                   PreprocessorCheck.find_directives([path])
    end
  end

  # The shape upstream uses: a gated enum member carries its own leading comma,
  # and a gated struct sits between ordinary definitions.
  def test_feature_gates_strip_removes_ifdef_blocks_with_their_directives
    input = <<~XDR
      %#include "xdr/Stellar-types.h"
      enum E
      {
          A = 0
      #ifdef CAP_0084_MUXED_CONTRACT
          ,
          B = 1
      #endif
      };
      #ifdef TEST_FEATURE
      struct TestNextType
      {
          int32 value;
      };
      #endif
      typedef int Foo;
    XDR

    assert_equal <<~XDR, FeatureGates.strip(input)
      %#include "xdr/Stellar-types.h"
      enum E
      {
          A = 0
      };
      typedef int Foo;
    XDR
  end

  def test_feature_gates_strip_keeps_ifndef_and_else_branches
    input = <<~XDR
      #ifdef X
      typedef int Gated;
      #else
      typedef int Fallback;
        #ifndef Y
      typedef int Kept;
        #endif
      #endif
      #ifdef X
        #ifndef Y
      typedef int InsideDroppedBlock;
        #else
      typedef int AlsoInsideDroppedBlock;
        #endif
      #endif
    XDR

    assert_equal "typedef int Fallback;\ntypedef int Kept;\n", FeatureGates.strip(input)
  end

  def test_feature_gates_strip_leaves_text_without_directives_unchanged
    input = "%#include \"a.h\"\r\ntypedef int Foo; // #ifdef in a comment\n\nstruct S { int a; };"
    assert_equal input, FeatureGates.strip(input)
  end

  def test_feature_gates_strip_rejects_what_it_cannot_evaluate
    ["#if defined(X)\n#endif\n", "#ifdef X\n#elif Y\n#endif\n", "#define X\n", "#ifdef X\n", "#endif\n", "#else\n"]
      .each do |input|
      assert_raises(FeatureGates::UnsupportedDirective, input.inspect) { FeatureGates.strip(input, "t.x") }
    end
  end

  private

  def fixture_paths
    Dir[File.join(FIXTURES_DIR, "*.x")].sort
  end

  def assert_fixture_snapshot(fixture_path)
    fixture_name = File.basename(fixture_path, ".x")
    snapshot_dir = File.join(SNAPSHOTS_DIR, fixture_name)

    Dir.mktmpdir("xdrgen-#{fixture_name}-") do |tmp_dir|
      generated_dir = File.join(tmp_dir, "generated")
      compile_fixture(fixture_path, generated_dir)

      if UPDATE_SNAPSHOTS
        FileUtils.rm_rf(snapshot_dir)
        FileUtils.mkdir_p(snapshot_dir)
        copy_normalized(generated_dir, snapshot_dir)
        next
      end

      assert File.directory?(snapshot_dir), <<~MSG
        Missing snapshot for #{fixture_name}.
        Run UPDATE_SNAPSHOTS=1 bundle exec ruby -Itest test/generator_snapshot_test.rb
      MSG

      assert_files_match(snapshot_dir, generated_dir, fixture_name)
    end
  end

  def compile_fixture(fixture_path, output_dir)
    FileUtils.mkdir_p(output_dir)
    Xdrgen::Compilation.new(
      [fixture_path],
      output_dir: output_dir,
      generator: CsharpGenerator,
      namespace: "StellarDotnetSdk.Xdr",
    ).compile
  end

  def assert_files_match(expected_dir, actual_dir, fixture_name)
    expected_files = collect_relative_files(expected_dir)
    actual_files = collect_relative_files(actual_dir)

    assert_equal expected_files, actual_files, <<~MSG
      Generated file list changed for fixture #{fixture_name}.
      Expected: #{expected_files.join(", ")}
      Actual:   #{actual_files.join(", ")}
    MSG

    expected_files.each do |relative_path|
      expected_path = File.join(expected_dir, relative_path)
      actual_path = File.join(actual_dir, relative_path)
      expected_content = normalize_eol(File.binread(expected_path))
      actual_content = normalize_eol(File.binread(actual_path))

      assert_equal expected_content, actual_content, <<~MSG
        Generated content changed for fixture #{fixture_name}: #{relative_path}
      MSG
    end
  end

  def collect_relative_files(root_dir)
    Dir.chdir(root_dir) do
      Dir.glob("**/*", File::FNM_DOTMATCH).sort.select { |path| File.file?(path) }
    end
  end

  # Generation emits platform-native line endings (CRLF on Windows); snapshots
  # are stored with LF so the suite passes on every OS.
  def copy_normalized(source_dir, target_dir)
    collect_relative_files(source_dir).each do |relative_path|
      source_path = File.join(source_dir, relative_path)
      target_path = File.join(target_dir, relative_path)
      FileUtils.mkdir_p(File.dirname(target_path))
      File.binwrite(target_path, normalize_eol(File.binread(source_path)))
    end
  end

  def normalize_eol(content)
    content.gsub("\r\n", "\n")
  end
end
