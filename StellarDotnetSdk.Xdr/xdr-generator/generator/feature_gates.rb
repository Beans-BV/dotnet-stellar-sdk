# Removes upstream feature-gated blocks from a stellar-xdr .x file the way the
# `curr` branch of stellar/stellar-xdr does: every feature is off, so an
# #ifdef block goes away with its directive lines, an #ifndef block stays, and
# #else flips the block. check_schemes_pin.rb uses it to rebuild the schemas a
# release tag should give us, independently of the `curr` branch we copy from.
#
# Upstream has only ever used #ifdef and #endif. Any directive this does not
# understand (#if, #elif, #define, ...) raises instead of being guessed at.
module FeatureGates
  class UnsupportedDirective < StandardError; end

  DIRECTIVE = /\A\s*#\s*(?<name>[a-z]+)\b/

  def self.strip(text, source = "(input)")
    output = []
    # One entry per open block: is this branch of it kept?
    stack = []
    text.each_line.with_index(1) do |line, number|
      directive = line.match(DIRECTIVE)
      unless directive
        output << line if stack.all?
        next
      end

      case directive[:name]
      when "ifdef" then stack.push(false)
      when "ifndef" then stack.push(true)
      when "else"
        raise UnsupportedDirective, "#{source}:#{number}: #else without #ifdef" if stack.empty?
        stack[-1] = !stack[-1]
      when "endif"
        raise UnsupportedDirective, "#{source}:#{number}: #endif without #ifdef" if stack.empty?
        stack.pop
      else
        raise UnsupportedDirective, "#{source}:#{number}: unsupported directive: #{line.strip}"
      end
    end
    raise UnsupportedDirective, "#{source}: #{stack.size} unterminated #ifdef block(s)" unless stack.empty?

    output.join
  end
end
