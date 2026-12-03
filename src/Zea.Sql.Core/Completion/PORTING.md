# Thiết kế completion chuyển từ DBeaver

`SqlCompletionEngine.Complete` tạo các mục gợi ý và edit UTF-16 chính xác từ snapshot editor và snapshot catalog. Engine không truy vấn database, ghi vào editor hoặc gọi Java. Mỗi request giữ syntax reader và cây truy vấn bất biến riêng.

[dbeaver-source-manifest.tsv](dbeaver-source-manifest.tsv) ghi đường dẫn tương đối trong upstream và hash SHA-256 của source DBeaver dùng trong bản chuyển đổi này. Các hash file xác định snapshot source; manifest không ghi Git revision upstream. Phần logic được chuyển đổi giữ ghi nhận Apache-2.0 và [giấy phép DBeaver](../Parsing/LICENSE.DBeaver.txt) hiện có.

<a id="thuat-toan-duoc-chuyen-doi"></a>

## Thuật toán được chuyển đổi

Bảng sau ánh xạ method Java sang triển khai C#. Đây là bản chuyển một phần hành vi, dùng bộ đọc phục hồi khác.

| Source và method DBeaver | Triển khai C# | Cách chuyển đổi |
| --- | --- | --- |
| `SQLQueryWordEntry.matches`, `TextUtils.fuzzyScore` | `CompletionSearchIndex.SearchPath` | Giữ điểm thưởng dãy con khi duyệt chỉ mục Lucene.NET. |
| `SQLQueryCompletionContext.obtainIdentifierParts`, `accomplishColumnReference`, `preparePrefixedColumnCompletions` | `InspectName`, `AddColumns`, `CompletionSyntaxReader.Matches` | Con trỏ tách phần lọc khỏi toàn bộ token sẽ thay thế. Qualifier được phân giải qua các nguồn đang nhìn thấy. |
| `SQLQueryCompletionContext.prepareNonPrefixedColumnCompletions`, `prepareTupleColumns`, `isColumnNameConflicting` | `AddColumns`, `AddSourceNames`, `VisibleSourceLevels` | Candidate lấy từ các bộ cột đã biết. Nguồn có alias hoặc cột mơ hồ được chèn kèm qualifier. Tên nguồn và cột ở scope trong che tên ở scope ngoài. |
| `SQLQueryCompletionContext.prepareTableCompletions`, `accomplishTableReference` | `AddTables`, `SchemaMatches`, `ObjectText` | Tiền tố schema và database giới hạn candidate. CTE và bảng cục bộ trong script bổ sung relation từ catalog. |
| `SQLQueryCompletionContext.prepareJoinConditionCompletions` | `AddJoins`, `TryJoinColumns` | Nguồn gốc cột được giữ lại để nối các đầu FK với nguồn đang nhìn thấy. Khóa ghép tạo một điều kiện nối bằng `AND`. |
| `SQLQueryCompletionContext.accomplishFromKnownOrigin`, nhánh mở rộng bộ cột | `AddExpansion`, `IsWildcardPosition` | Wildcard trong danh sách SELECT mở rộng các bộ cột đầy đủ đang nhìn thấy. Bộ cột chưa biết hoặc chưa đầy đủ không tạo gợi ý này. Wildcard có qualifier thay toàn bộ vùng gồm qualifier. |
| `SQLQueryCompletionTextProvider.visitColumnName`, `prepareObjectName`, `prepareQualifiedName` | `SourcePrefix`, `Quote`, `ObjectText` | Alias nguồn giữ cách viết gốc. Thành phần identifier dùng dấu trích dẫn của dialect và lặp đôi ký tự đóng. Relation ngoài schema mặc định được chèn bằng tên có schema. |
| `SQLQueryCompletionTextProvider.visitBuiltinFunction`, `visitProcedure`, `visitLocalVariable`, `visitJoinCondition` | `AddBuiltins`, `AddRoutines`, `AddVariables`, `AddJoins` | Hàm được chèn kèm ngoặc nếu chưa có. Các dạng giá trị hiện tại đặc biệt của PostgreSQL được chèn không có ngoặc. Procedure SQL Server trong `EXEC` chèn tên mà không dùng cú pháp tham số JDBC tổng quát. |
| Nhóm hàm và quy tắc hoa/thường identifier của `PostgreDialect`, `SQLConstants.SQL2003_FUNCTIONS`, `PostgreConstants.DATA_TYPE_ALIASES` | Danh sách dự phòng PostgreSQL, `CompletionLexing.Read`, `Quote` | Hàm, kiểu, keyword và dấu trích dẫn PostgreSQL thay mặc định SQL Server cho dialect này. Identifier không có trích dẫn trong truy vấn được chuyển về chữ thường. Tên có trích dẫn giữ nguyên hoa/thường. |
| `SQLQueryCompletionSet` | Tạo `CompletionEdit` trong `CompletionCandidate.CreateItem` và `AddExpansion` | Mỗi mục giữ vị trí và độ dài thay thế riêng. `ExpectedText` thêm điều kiện xác minh tại host. Edit giữa từ thay toàn bộ thành phần tên, gồm cả dấu trích dẫn đóng đã có. |
| `SQLQueryRowsProjectionModel.resolveRowDataImpl` | `CompletionSyntaxReader.Project`, `AddColumns` | Đầu ra projection giữ tên, kiểu nếu biết và nguồn gốc cột từ bảng gốc. Alias projection SQL Server nhìn thấy trong `ORDER BY`. |
| `SQLQueryRowsCorrelatedSourceModel.prepareColumnsCorrelation`, `replaceWithAlias` | `Rename`, các biến thể đóng của `RowSource` | Danh sách cột CTE và bảng dẫn xuất tường minh đổi tên bộ cột đầu ra. Nguồn dẫn xuất chỉ công bố bộ cột đầu ra của nó thay vì cột bảng gốc. |
| `SQLQueryRowsCteModel.resolveRowSourcesImpl` | `CompletionSyntaxReader.Build`, `ReplaceCte` | Binding CTE thuộc scope câu lệnh. Tự tham chiếu PostgreSQL cần `WITH RECURSIVE` và bị ẩn khỏi nhánh đầu của phép toán tập hợp. Danh sách đầu ra tường minh cung cấp tên bộ cột đệ quy. |
| `SQLQueryRowsDataContext.combine`, `resolveColumn` | `QueryScope`, `ResultColumn`, `ColumnOrigin` | Cây truy vấn xác định tham chiếu truy vấn ngoài và cách ly scope. Chỉ đường tổ tiên của vị trí con trỏ cung cấp nguồn. |
| `LSMInspections.collectFollowingTerms`, `performPresenceTests`, `performSubtreeTests`, `collectTokenPredictions`, `runAtn` | `CompletionGrammarInspector`, `AddKeywords` | Duyệt ATN có giới hạn để ghi các từ mong đợi và nhóm identifier từ tiền tố token. Các từ mong đợi đáng tin cậy giới hạn gợi ý keyword qua chính sách dialect. Bộ đọc phục hồi vẫn quản lý scope nguồn dữ liệu. |

`CompletionLexing` dùng lại `SQLStandardLexer` đã sinh, với predicate theo dialect và input UTF-16 hỗ trợ hủy. Lớp nhận diện từ vựng bao quanh lexer giữ chuỗi, comment và dấu trích dẫn identifier, kể cả khi chưa hoàn chỉnh. Dollar tag PostgreSQL phải khớp chính xác và được phân biệt với dấu dollar trong identifier. Escape string PostgreSQL giữ các dấu nháy đơn đã escape. Các vùng được bảo vệ bị che bằng khoảng trắng cùng độ dài trước khi lex, giữ offset gốc và ngăn nội dung literal trở thành binding SQL. Identifier chưa hoàn chỉnh tại con trỏ có thể phục hồi ở ranh giới mệnh đề phía sau để vẫn đọc được hậu tố `FROM`.

`CompletionSyntaxReader` phục hồi truy vấn trực tiếp từ token lexer và các cặp ngoặc. Reader không gọi parser nghiêm ngặt `DbeaverSqlParser.Parse` của formatter. Các record truy vấn là bất biến và biến thể nguồn dữ liệu là tập đóng. Truy vấn con vô hướng có thể tham chiếu tổ tiên. Thân CTE và bảng dẫn xuất thông thường được cách ly. `APPLY` chỉ thấy các nguồn ngoài đứng trước. Các nhánh `UNION` và câu lệnh không có dấu chấm phẩy giữ scope nguồn riêng. Phục hồi dừng sau 64 scope truy vấn lồng nhau.

Tên kiểu trong catalog được phân tích thành các thành phần identifier đã bỏ trích dẫn tại ranh giới metadata. Parser giữ dấu chấm bên trong tên có trích dẫn và gỡ escape ký tự trích dẫn lặp đôi trước khi so khớp và chèn. Bộ cột truy vấn và nguồn có cờ mức đầy đủ để phép mở rộng không âm thầm bỏ nguồn chưa biết.

`CompletionCatalogIndex` tạo một bộ chuyển đổi trạng thái hữu hạn (FST) của Lucene.NET cho mỗi snapshot schema. Ứng dụng chuẩn bị chỉ mục khi cập nhật hoặc nạp lại cache. Mỗi phiên gợi ý liên kết các tên trong phạm vi SQL với chỉ mục chung và giữ riêng bí danh, CTE, biến cùng các chỉnh sửa văn bản. Tên có sẵn trong chỉ mục và tên cục bộ dùng chung cách tính điểm theo thứ tự điểm mã Unicode, kể cả dấu câu trong tên có trích dẫn. Tên trùng khớp hoàn toàn xếp trước tiền tố, rồi đến tên khớp đủ dãy con. Điểm dãy con có thưởng cho ký tự đầu, ranh giới từ và các ký tự khớp liên tiếp. `PreparedCompletion` tái sử dụng các liên kết khi gõ hoặc xóa ký tự.

<a id="hop-dong-edit-completion"></a>

## Hợp đồng edit completion

Con trỏ request và vùng edit trả về dùng offset UTF-16 trong tài liệu gốc. Chỉ áp dụng edit khi tài liệu đã chụp và `ExpectedText` vẫn khớp.

```csharp
using Zea.SqlFormat.Completion;

var request = new CompletionRequest("SELECT c.Na FROM dbo.Customer c", 11);
var catalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
	[new("dbo", "Customer", false, [new("Name", "nvarchar")])], [], []);
var batch = new SqlCompletionEngine().Complete(request, catalog);
var item = batch.Items.Single(i => i.Kind == CompletionKind.Column);
var sql = request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
```

SQL sau edit là `SELECT c.Name FROM dbo.Customer c`.

<a id="kiem-tra-grammar"></a>

## Kiểm tra grammar

`CompletionGrammarInspector.Inspect` dùng ATN của `SQLStandardLexer` và `SQLStandardParser` đã sinh. Inspector đọc tiền tố token trước con trỏ mà không gọi parser formatter nghiêm ngặt hoặc phân giải đối tượng catalog. Từ hoặc identifier có trích dẫn chạm con trỏ là phần lọc completion và chưa được tiêu thụ. Vì vậy, `ORDER B|Y` dự đoán `BY`. `ExpectedWords` chứa từng token theo thứ tự ordinal.

`IsReliable` yêu cầu duyệt xong mà không phục hồi, gặp predicate hay transition chưa hỗ trợ, thiếu lookahead hoặc chạm giới hạn tài nguyên. Kết quả không đáng tin cậy vẫn có thể chứa dự đoán, nhưng bên gọi giữ chính sách phục hồi riêng. Khi hết giới hạn công việc, inspector trả `CompletionGrammarInspection.Unavailable`. Hủy request ném `OperationCanceledException`.

Giới hạn mỗi request gồm 32.768 đơn vị mã UTF-16 ở tiền tố, 1.024 token, 16.384 cấu hình mỗi lượt duyệt, 65.536 frame gọi được intern, độ sâu gọi 96 và 250.000 bước công việc. Hậu tố không dùng hạn mức tiền tố.

Mỗi cấu hình ATN giữ số trạng thái, frame gọi được intern và mức chưa chắc chắn. Frame giữ frame bao ngoài, trạng thái trở về, rule, độ sâu và mức lồng rule bị loại trừ. Rule trở về qua điểm tiếp tục đã ghi. Thực thi tiền tố giữ mọi đường khớp. Dự đoán theo transition epsilon và rule mà không tiêu thụ token tiếp theo. Thu thập keyword loại trừ thân rule identifier và phục hồi.

Các method kiểm tra được chuyển từ `plugins/org.jkiss.dbeaver.model.lsm/src/org/jkiss/dbeaver/model/stm/LSMInspections.java` của DBeaver, được ghi trong [manifest source](dbeaver-source-manifest.tsv).

| Method DBeaver | Method C# | Hành vi |
| --- | --- | --- |
| `runAtn` | `Inspection.Run`, `Inspection.Walk` | Duyệt các đường tiền tố khớp với giới hạn công việc và frame gọi. |
| `collectFollowingTerms` | `Inspection.Walk` với token null | Thu thập transition token kế tiếp và khả năng đi tới rule. |
| `performPresenceTests` | `RecordFrame`, `RecordRule` | Ghi rule liên quan từ các ngăn xếp gọi còn tồn tại. |
| `performSubtreeTests` | `RecordFrame` | Giữ kiểm tra cây con không mong đợi cho điều kiện, mục SELECT và tham chiếu bảng. |
| `collectTokenPredictions`, `getTransitionTokens` | `CollectWords` | Đọc nhãn atom, range và set. Wildcard và tập phủ định không cung cấp từ. |
| `inspectAbstractSyntaxAtState` | Tạo kết quả `Inspection.Run` | Kết hợp sự hiện diện và khả năng đi tới thành các cờ nhóm. |
| `prepareAbstractSyntaxInspection`, `inspectAbstractSyntaxAtTreeState` | `ReadPrefix`, `Inspection.Run` | Dựng lại trạng thái gọi từ thực thi tiền tố. |

Inspector dùng tên token keyword đã sinh thay registry từ dành riêng của DBeaver. Grammar chấp nhận một số cấu trúc ngoài dialect, nên duyệt đáng tin cậy không xác nhận server chấp nhận SQL. Chính sách dialect giới hạn từ được gợi ý. Action và predicate phụ thuộc ngữ cảnh làm đường duyệt mất độ tin cậy khi không thể xác định kết quả từ tiền tố.

Reader ngữ nghĩa vẫn đọc toàn bộ buffer để phân giải nguồn trong hậu tố `FROM`, đầu ra CTE, alias và scope tham chiếu truy vấn ngoài. Cơ chế dự phòng grammar giữ hành vi completion ngữ nghĩa.

`AddKeywords` giữ danh sách phục hồi của dialect khi kiểm tra không đáng tin cậy. Kết quả đáng tin cậy cung cấp từng từ riêng. Builder giữ gợi ý ghép khi từ đầu được mong đợi và được chính sách dialect cho phép. Mệnh đề `ORDER` hoặc `GROUP` chưa hoàn chỉnh gợi ý `BY` trước khi tiếp tục gợi ý cột.

<a id="hanh-vi-da-co-checks"></a>

## Hành vi đã có checks

[CompletionChecks](../../../scripts/CompletionChecks/README.md) chạy các tình huống C# có kết quả xác định. Checks kiểm tra có hoặc không có candidate, SQL cuối chính xác, escape trích dẫn, xếp hạng lặp lại và hủy request. Các ca gồm tiền tố catalog và schema, nguồn ở hậu tố, CTE, bảng dẫn xuất, tham chiếu truy vấn ngoài, che khuất tên, cách ly ngang cấp, phép toán tập hợp, `APPLY`, mở rộng wildcard, `INSERT`, `UPDATE`, biến và bảng script, routine, kiểu dữ liệu, điều kiện FK và văn bản được bảo vệ. Checks UTF-16 gồm CRLF, identifier có dấu và ký tự ngoài BMP trước edit. Regression bổ sung gồm tên kiểu được provider trích dẫn, phép gán `SET` tiếp theo, chặn wildcard cho nguồn chưa biết, viết tắt fuzzy, hoa/thường identifier và CTE PostgreSQL, ép kiểu, dollar string, danh sách dự phòng native và gợi ý tiếp mệnh đề theo grammar.

[CompletionGrammarChecks](../../../scripts/CompletionGrammarChecks/README.md) kiểm tra trực tiếp inspector. Các ca gồm từ mong đợi hợp lệ và bị cấm, nhóm ngữ cảnh, dự phòng có giới hạn, hủy request, kết quả xác định, kiểm tra đồng thời nhiều dialect và giữ nguyên đầu ra formatter.

Bộ so sánh catalog SQL Server quyết định phân giải ngữ nghĩa và che khuất tên. PostgreSQL so sánh ordinal sau khi chuyển token không có trích dẫn về chữ thường, kể cả khi provider metadata cung cấp cờ không phân biệt hoa/thường tổng quát. Sau khi phân giải ngữ nghĩa, chỉ mục dùng `OrdinalIgnoreCase` cho khớp chính xác và tiền tố, rồi so khớp dãy con bằng chữ thường theo locale bất biến. Khi thiếu metadata, engine vẫn cho phép keyword, hàm và kiểu dự phòng của dialect, cùng đầu ra suy ra cục bộ. Engine không thực thi buffer editor.

Relation PostgreSQL không có schema tuân theo `SearchPath` có thứ tự của catalog. Khi không truyền path, engine chỉ dùng `DefaultSchema`; path rỗng tường minh không phân giải relation không có schema nào. Danh sách cột CTE và bảng dẫn xuất chưa đầy đủ giữ các cột đầu ra còn lại. Mở rộng wildcard giữ nguồn cùng scope có tên cuối trùng nhau và thêm qualifier cho cột.

| Điều kiện SQL hoặc catalog | Hành vi completion |
| --- | --- |
| `WITH x(k) AS (SELECT isbn,title FROM public.books) SELECT * FROM x` | Mở rộng gồm `k, title`. |
| `SELECT * FROM (SELECT isbn,title FROM public.books) x(k)` | Mở rộng gồm `x.k, x.title`. |
| Hai cột đầu ra với ba alias | Không có mở rộng wildcard. |
| Bộ cột có wildcard hoặc nguồn chưa phân giải | Không có mở rộng wildcard. |
| PostgreSQL `SELECT * FROM a.orders CROSS JOIN b.orders` | Mở rộng gồm cả hai bộ cột với qualifier `a.orders` và `b.orders`. |
| `orders` với search path `public,a,b` | Phân giải dùng mục path khớp đầu tiên. |
| Relation duy nhất `other.hidden` nằm ngoài path | `hidden` không có schema vẫn chưa được phân giải. |

<a id="gioi-han-da-biet"></a>

## Giới hạn đã biết

- Checks dùng expected output cố định suy ra từ source đã đọc và ngữ nghĩa SQL. Checks không dùng corpus so sánh khác biệt được ghi từ DBeaver hoặc SQLPrompt. Chưa chứng minh tương đương đầy đủ về candidate, xếp hạng hoặc chèn.
- Kiểm tra ATN là bản chuyển một phần với giới hạn công việc tường minh. Predicate chưa chắc chắn và đường chưa hỗ trợ giữ danh sách phục hồi. Chưa chuyển đầy đủ điều phối theo nguồn gốc ngữ nghĩa và phục hồi dự đoán parser DBeaver. Chính sách keyword của dialect chỉ bao phủ ngữ cảnh đã kiểm chứng, chưa phải toàn bộ từ vựng grammar.
- Chưa triển khai tùy chọn completion, tự tạo alias, so khớp theo locale, tùy chọn đổi hoa/thường và thứ tự gợi ý DBeaver chính xác. Xếp hạng có kết quả xác định trong phạm vi engine này.
- T-SQL và PostgreSQL có các tình huống engine đã kiểm chứng. Chưa xác lập tương đương completion đầy đủ cho dialect. Danh sách hàm và kiểu dự phòng PostgreSQL chưa đầy đủ. Chọn dialect chưa hỗ trợ không tạo gợi ý completion.
- Thân stored procedure, khối thủ tục lồng nhau, `MERGE`, `PIVOT`, `UNPIVOT`, natural join, `USING`, hàm tạo giá trị bảng và biểu thức riêng của dialect chưa có mô hình ngữ nghĩa đầy đủ. Tách câu lệnh không có dấu chấm phẩy là heuristic phục hồi.
- Metadata tham số hàm không mô tả được bộ cột trả về của hàm trả bảng. Overload routine, thành viên composite, sequence, cột giả và catalog liên kết server cần thêm hợp đồng và chuyển source.
- Danh sách alias cột của bảng gốc và tham chiếu scope ngoài có schema bị nguồn scope trong cùng tên cuối che khuất chưa có mô hình ngữ nghĩa đầy đủ.
- Bảng cục bộ trong script lấy từ câu lệnh `CREATE TABLE #name` và `DECLARE @name TABLE` phía trước. Engine không phát hiện `SELECT INTO`, SQL động hoặc bảng tạm được tạo ở nơi khác. Biến được đặt lại tại `GO`. Bảng tạm tồn tại qua `GO` tới khi script có `DROP TABLE`.
- CTE đệ quy có danh sách cột tường minh có đầu ra đã biết. Suy ra đầu ra đệ quy không có danh sách, tham chiếu CTE phía trước và suy luận kiểu biểu thức đầy đủ còn thiếu. Suy ra đầu ra ép kiểu PostgreSQL bao phủ tham chiếu cột trực tiếp với kiểu có qualifier đơn giản, modifier và hậu tố mảng. Biểu thức ép kiểu nhiều từ và identifier dùng Unicode escape còn thiếu.
- Phục hồi identifier có trích dẫn ưu tiên giữ mệnh đề hậu tố khi identifier chưa hoàn chỉnh. SQL sai định dạng mơ hồ không phải lúc nào cũng phân biệt được tên thật có khoảng trắng với mệnh đề phía sau.
- Checks engine thuần không chứng minh đọc editor ngoài, giữ focus, hành vi popup, áp dụng edit có bảo vệ hoặc undo. Host Windows phải kiểm chứng riêng các hành vi đó.
