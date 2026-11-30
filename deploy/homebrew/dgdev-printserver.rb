# Homebrew formula for DgDev.PrintServer. The version and the two checksums are filled in by
# deploy/homebrew/update-formula.sh from the SHA256SUMS of a release; publish the result in a tap
# (see deploy/homebrew/README.md).
class DgdevPrintserver < Formula
  desc "Mini print server that watches a folder and sends the files to a printer"
  homepage "https://github.com/dgastaldo/DgDevelopment.PrintServer"
  version "0.0.0"
  license "AGPL-3.0-only"

  on_arm do
    url "https://github.com/dgastaldo/DgDevelopment.PrintServer/releases/download/v#{version}/printserver-osx-arm64.tar.gz"
    sha256 "0000000000000000000000000000000000000000000000000000000000000000"
  end

  on_intel do
    url "https://github.com/dgastaldo/DgDevelopment.PrintServer/releases/download/v#{version}/printserver-osx-x64.tar.gz"
    sha256 "0000000000000000000000000000000000000000000000000000000000000000"
  end

  def install
    libexec.install Dir["*"]
    bin.install_symlink libexec/"PrintServer.Host" => "printserver"
    (etc/"printserver").mkpath
    (var/"printserver/inbox").mkpath
    (etc/"printserver/appsettings.json").write <<~JSON unless (etc/"printserver/appsettings.json").exist?
      {
        "Urls": "http://127.0.0.1:5000",
        "Printing": { "Backend": "Auto" },
        "Watcher": { "Path": "#{var}/printserver/inbox" }
      }
    JSON
  end

  service do
    run [opt_libexec/"PrintServer.Host"]
    keep_alive true
    working_dir opt_libexec
    environment_variables PRINTSERVER_CONFIG: etc/"printserver/appsettings.json"
    log_path var/"log/printserver.log"
    error_log_path var/"log/printserver.log"
  end

  def caveats
    <<~EOS
      The configuration is #{etc}/printserver/appsettings.json and the inbox is #{var}/printserver/inbox.
      Start the service with:
        brew services start dgdev-printserver
    EOS
  end

  test do
    assert_predicate bin/"printserver", :exist?
    assert_predicate libexec/"PrintServer.Host", :executable?
  end
end
