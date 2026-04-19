## High-Performance Data Modeling

### The Scenario

Our system handles thousands of companies. We have moved away from Relational databases to DynamoDB to handle massive scale. However, we need to satisfy a complex set of business requirements using Single Table Design.

You must design a schema for a single DynamoDB table that supports the following access patterns efficiently (using Query, never Scan).

### Main Query

Given a CompanyID, fetch the current Company metadata, the full history of metadata changes (versions), and all Users belonging to that company, all in one single network request.

### Complications

- Users can log in using their email. We need to find a User record by their Email across the entire system (all companies combined) instantly.
- Some companies have 50,000 users. How do you ensure main query doesn't fail or time out due to the 1MB response limit in DynamoDB?

---

### Tasks

#### 1. Schema Design

Propose the Partition Key (PK) and Sort Key (SK) values for the following entities:

- **Company Metadata (Current)**: What are the PK/SK?
  - PK: Company#{Id}
  - SK: root

- **Company Version History (Audit Trail)**: How do you store previous versions?
  - PK: Company#{Id}
  - SK: v{VersionNumber}

- **User Records**: What are the PK/SK?
  - PK: Company#{Id}
  - SK: User#{Email}

#### 2. Versioning

If an admin updates the company name, we need to preserve the old name for legal audit.

- How do you store the v1, v2, v3 records?

I would add a new record. Basically copy the current and set the SK to v{VersionNumber} and use the same PK.

- When performing main query, how do you ensure the "Current/Latest" version is easy to identify among the history?

Because I am using root as the SK I can find the latest version by that.

#### 3. Global Secondary Index (GSI)

- Explain how you would design a GSI to satisfy lookup by email complication.

If the system only wants to look for the user with a specific email. It can't if it doesn't know the CompanyId to go to the partition with that key or I will have to use Scan instead of Query.
That's why I should add the GSI so that I can Query the PK of the GSI. I would set the PK to User#{Email} and SK to Company#{Id} because that is the PK of our main data. With that you can query anything again.
I saw that there is a possibility for attribute projections so maybe I can add something like a password hash for the login process. So I don't have to query using the Company#{Id} SK to get the other attributes for that email.

- What would be the PK and SK of this index?
  - PK: User#{Email}
  - SK: Company#{Id}

#### 4. Implementation

- Describe the parameters for your Query call for main query.

My main query would have the partition key set to a specific value of Company#{Id}. I will not set the sort key so that everything under the partition returns in one call as requested.

Because the metadata, versions and users are all in the partition with that key I will get a result with the current company, all versions and all users.

- How do you use the Sort Key to ensure Users and Metadata come back together?

I would not set the sort key since all of them are located under the same partition.

- How would you handle Pagination if a company has thousands of users?

The pagination is done using LastEvaluatedKey and ExclusiveStartKey values. The limit for a response is 1MB and if that limit is reached the result will include the LastEvaluatedKey property. If it's included we know that there is more data to fetch, and we can run the same query again but set ExclusiveStartKey to the value of the returned LastEvaluatedKey.

- Describe the KeyConditionExpression and ExpressionAttributeValues required to pull the "Item Collection."

The KeyConditionExpression is like an expression with placeholders. The ExpressionAttributeValues gives the values to the placeholders in the KeyConditionExpression.

So for example:

If KeyConditionExpression is PK = :myVariableForPk
the ExpressionAttributeValues would be {":myVariableForPk": "Company#1"}

- You may use the standard AWS SDK or high-performance alternatives (e.g., EfficientDynamoDB). Regardless of the tool, explain how you leverage the Partition Key and Sort Key to avoid multiple round-trips to the database.

If you mean how I would do something that would be parallel to a join in SQL without querying the database multiple times I can say this.

The PK is chosen so that the companies are separated into partitions that the database knows where to find. You use the SK to "perform a join in advance" basically.
The SK root is to point you to the latest version of the company and it's attributes. The SK User#{Email} is basically pre-performing "JOIN users AS u ON c.id = u.companyId".
I set the SK for versions and users to get all that data to live under the same partition and organized by the SK.

If for a different case, you want the company with a specific user you query using the PK and the SK with values for that company and user. (the company id and user's email).

