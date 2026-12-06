---
name: de05-graphql-schema-doc
description: Viết tài liệu lược đồ GraphQL (SDL) và các truy vấn mẫu cho phần đọc job của Đề tài 05 vào docs/graphql-schema.md. Dùng cùng hoặc sau skill de05-graphql-jobs-api.
---

# Tài liệu lược đồ GraphQL - Đề tài 05

## Use this skill when
- Cần mô tả hợp đồng đọc job bằng SDL và nêu cách Client dùng truy vấn cho từng màn hình.

## Do not use this skill when
- Cần cài đặt bộ phân giải hay thư viện GraphQL (ngoài phạm vi).

## Instructions
Tạo `docs/graphql-schema.md` gồm:
1. **Lược đồ SDL** khớp đúng những gì API hỗ trợ:
   ```graphql
   type Job {
     id: ID!
     fileId: ID!
     fileName: String!
     processingType: String!
     status: String!
     resultPath: String
     errorMessage: String
     createdAt: String!
     updatedAt: String!
   }

   type Query {
     jobs: [Job!]!
   }
   ```
2. Giải thích ngắn: dấu `!` là không null; `[Job!]!` là danh sách không null và mỗi phần tử không null; `resultPath` và `errorMessage` có thể null vì chỉ có khi job `Completed` hoặc `Failed`.
3. **Hai truy vấn mẫu** và màn hình dùng chúng:
   - Danh sách gọn: `query { jobs { id status } }`.
   - Bảng theo dõi: `query { jobs { id fileName processingType status createdAt } }`.
4. **Giới hạn hiện tại**: chỉ có `jobs`, không có tham số, không có trường lồng, không có mutation/subscription; trường ngoài danh sách trả `400` kèm `errors`.
5. **Khi nào dùng REST, khi nào dùng GraphQL** trong dự án này (một bảng ngắn: tạo file/job và tải kết quả dùng REST; đọc tổng hợp theo trường dùng GraphQL).
Không viết nội dung sai với code thực tế; nếu code khác SDL thì sửa SDL cho khớp code.
